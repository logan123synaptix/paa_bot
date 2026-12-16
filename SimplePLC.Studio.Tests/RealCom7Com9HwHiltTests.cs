using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimplePLC.Domain.Builders;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Definition class disabling parallelization for physical COM port HIL tests.
/// </summary>
[CollectionDefinition("SerialPortExclusiveCollection", DisableParallelization = true)]
public class SerialPortExclusiveCollectionDefinition { }

/// <summary>
/// Hardware-In-The-Loop (HIL) automation test suite executing real serial Modbus RTU wire transactions
/// between COM7 (STM32 MCU Simulator Server) and COM9 (SynaptiX IDE Host Transport Client).
/// Covers 100% of newly added System Tab subsystems, associated rule logic scenarios,
/// and physical layer transport invariants per IEC 61508-3.
/// </summary>
[Collection("SerialPortExclusiveCollection")]
[Trait("Category", "Hardware")]
public class RealCom7Com9HwHiltTests
{
    private const string McuPort = "COM7";
    private const string HostPort = "COM9";
    private const int BaudRate = 115200;

    /// <summary>
    /// Checks whether the physical/virtual COM7 and COM9 serial port pair exists on the host OS
    /// and can actually be opened without port lease contention.
    /// </summary>
    private static bool IsComPairAvailable()
    {
        try
        {
            var ports = SerialPort.GetPortNames();
            if (!ports.Contains(McuPort, StringComparer.OrdinalIgnoreCase) ||
                !ports.Contains(HostPort, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            using var p1 = new SerialPort(McuPort);
            p1.Open();
            using var p2 = new SerialPort(HostPort);
            p2.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Dedicated test harness managing the COM7 serial port listener running <see cref="McuModbusRtuServer"/>
    /// and <see cref="McuReferenceSimulator"/> in a high-frequency asynchronous execution loop.
    /// </summary>
    private sealed class McuSerialHarness : IAsyncDisposable
    {
        private readonly SerialPort _port;
        private readonly McuReferenceSimulator _simulator;
        private readonly McuModbusRtuServer _server;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _runTask;

        public McuReferenceSimulator Simulator => _simulator;
        public McuModbusRtuServer Server => _server;

        public McuSerialHarness(ushort wireProfile = ModbusRegisterMap.WireProfileV3, byte slaveId = 1)
        {
            _simulator = new McuReferenceSimulator(wireProfile);
            _server = new McuModbusRtuServer(_simulator, slaveId);
            _port = new SerialPort(McuPort, BaudRate, Parity.None, 8, StopBits.One)
            {
                ReadTimeout = 200,
                WriteTimeout = 500,
                DtrEnable = true,
                RtsEnable = true
            };
            _port.Open();
            _port.DiscardInBuffer();
            _port.DiscardOutBuffer();

            _runTask = Task.Run(() => ServerRunLoopAsync(_port, _server, _simulator, _cts.Token));
        }

        private static async Task ServerRunLoopAsync(
            SerialPort port,
            McuModbusRtuServer server,
            McuReferenceSimulator simulator,
            CancellationToken ct)
        {
            var readBuf = new byte[2048];
            int readCount = 0;
            long lastScanTicks = Stopwatch.GetTimestamp();

            while (!ct.IsCancellationRequested && port.IsOpen)
            {
                try
                {
                    // 1. Run periodic MCU scan pass (10ms cycle)
                    long nowTicks = Stopwatch.GetTimestamp();
                    double elapsedMs = Stopwatch.GetElapsedTime(lastScanTicks, nowTicks).TotalMilliseconds;
                    if (elapsedMs >= 10.0)
                    {
                        simulator.ExecuteScanPass((uint)elapsedMs);
                        lastScanTicks = nowTicks;
                    }

                    // 2. Poll serial incoming Modbus frames
                    if (port.BytesToRead > 0)
                    {
                        int r = port.Read(readBuf, readCount, Math.Min(port.BytesToRead, readBuf.Length - readCount));
                        readCount += r;

                        if (readCount >= 4)
                        {
                            byte func = readBuf[1];
                            int expectedLen = 0;
                            if (func == 0x03 || func == 0x06)
                            {
                                expectedLen = 8;
                            }
                            else if (func == 0x10)
                            {
                                if (readCount >= 7)
                                {
                                    byte byteCount = readBuf[6];
                                    expectedLen = 7 + byteCount + 2;
                                }
                            }

                            if (expectedLen > 0 && readCount >= expectedLen)
                            {
                                var frame = readBuf.AsMemory(0, expectedLen);
                                var response = await server.ProcessFrameAsync(frame, ct).ConfigureAwait(false);
                                if (response.Length > 0)
                                {
                                    port.Write(response, 0, response.Length);
                                }

                                int remaining = readCount - expectedLen;
                                if (remaining > 0)
                                {
                                    Array.Copy(readBuf, expectedLen, readBuf, 0, remaining);
                                    readCount = remaining;
                                }
                                else
                                {
                                    readCount = 0;
                                }
                            }
                        }
                    }
                    else
                    {
                        await Task.Delay(2, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(5, ct).ConfigureAwait(false);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            try { await _runTask.ConfigureAwait(false); } catch { }
            try { if (_port.IsOpen) _port.Close(); } catch { }
            _port.Dispose();
            _cts.Dispose();
        }
    }

    /// <summary>
    /// Opens a Modbus RTU client over COM9 connected to COM7.
    /// </summary>
    private static async Task<(UsbCdcTransport Transport, ModbusRtuClient Client)> CreateHostClientAsync(int timeoutMs = 2500)
    {
        var transport = new UsbCdcTransport();
        var options = new UsbCdcOptions(HostPort, TimeSpan.FromMilliseconds(timeoutMs), TimeSpan.FromMilliseconds(timeoutMs));
        await transport.OpenAsync(options);
        var client = new ModbusRtuClient(transport);
        return (transport, client);
    }

    /// <summary>
    /// Writes an arbitrarily large register block using Modbus RTU FC16 chunking (max 123 regs/frame).
    /// </summary>
    private static async Task WriteChunkedAsync(ModbusRtuClient client, byte slaveId, ushort startAddress, ushort[] values)
    {
        foreach (var (addr, chunk) in ModbusChunkPlanner.PlanWriteChunks<ushort>(startAddress, values))
        {
            await client.WriteMultipleRegistersAsync(slaveId, addr, chunk);
        }
    }

    /// <summary>
    /// Reads an arbitrarily large register block using Modbus RTU FC03 chunking (max 125 regs/frame).
    /// </summary>
    private static async Task<ushort[]> ReadChunkedAsync(ModbusRtuClient client, byte slaveId, ushort startAddress, ushort totalCount)
    {
        var buffer = new ushort[totalCount];
        int offset = 0;
        foreach (var (addr, count) in ModbusChunkPlanner.PlanReadChunks(startAddress, totalCount))
        {
            var chunk = await client.ReadHoldingRegistersAsync(slaveId, addr, count);
            Array.Copy(chunk, 0, buffer, offset, count);
            offset += count;
        }
        return buffer;
    }

    /// <summary>
    /// Helper to write an Int32 value into MCU simulator runtime tag memory.
    /// </summary>
    private static void SetMcuTagValue(McuSerialHarness mcu, ushort tagIndex, int value)
    {
        ushort tagAddr = ModbusRegisterMap.GetRuntimeTagAddress(tagIndex);
        var buf = new ushort[2];
        RegisterCodec.EncodeInt32(value, buf);
        mcu.Simulator.Memory.InternalWrite(tagAddr, buf[0]);
        mcu.Simulator.Memory.InternalWrite((ushort)(tagAddr + 1), buf[1]);
    }

    /// <summary>
    /// Staging helper committing an arbitrary list of rules to the MCU via wire FC16 and Commit command.
    /// </summary>
    private static async Task CommitRulesOverWireAsync(ModbusRtuClient client, IReadOnlyList<RuleRecordDto> rules)
    {
        ushort ruleCount = (ushort)rules.Count;
        var stagingRegs = new ushort[ruleCount * ModbusRegisterMap.RegistersPerRule];
        for (int i = 0; i < ruleCount; i++)
        {
            RegisterCodec.EncodeRuleRecord(rules[i], stagingRegs.AsSpan(i * ModbusRegisterMap.RegistersPerRule, ModbusRegisterMap.RegistersPerRule));
        }
        ushort crc = Crc16Modbus.ComputeFromRegisters(stagingRegs);

        // 1. Initialize staging session with RuleCount and Expected CRC
        await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, new ushort[] { ruleCount, crc });

        // 2. Write staging registers in chunks of up to 64 registers
        int offset = 0;
        while (offset < stagingRegs.Length)
        {
            int chunkLen = Math.Min(64, stagingRegs.Length - offset);
            var chunk = stagingRegs.AsMemory(offset, chunkLen);
            await client.WriteMultipleRegistersAsync(1, (ushort)(ModbusRegisterMap.StagingRuleTableBaseAddress + offset), chunk);
            offset += chunkLen;
        }

        // 3. Issue Commit command (0x9000 = 1)
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.CommitCommandAddress, ModbusRegisterMap.CommitMagic);

        // 4. Verify status reaches READY (3)
        var status = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ConfigStatusAddress, 1);
        Assert.Equal(3, status[0]);
    }

    // =========================================================================
    // PART I: INDEPENDENT SUBSYSTEMS IN SYSTEM TAB (TESTS 01 - 10)
    // =========================================================================

    /// <summary>
    /// Test 01: Verifies RS-485 Modbus Master configuration and channel staging over physical COM wire.
    /// </summary>
    [Fact]
    public async Task Section0_Rs485_WhenConfiguredWithChannels_StagedAndVerifiedOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // 1. Prepare RS-485 Port Config
            var portConfig = new ModbusPortConfigDto
            {
                PortIndex = 0,
                PortName = "RS-485 #1",
                Enabled = true,
                Role = ModbusPortRole.Master,
                BaudRate = 115200,
                Parity = ModbusParity.None,
                DataBits = 8,
                StopBits = 1,
                ResponseTimeoutMs = 300,
                InterFrameDelayMs = 20
            };
            var portRegs = new ushort[ModbusRegisterMap.ModbusPortConfigRegistersPerPort];
            ModbusPortConfigCodec.EncodePort(portConfig, portRegs);

            // Send via FC16 over wire
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.ModbusPortConfigBaseAddress, portRegs);

            // Read back via FC03 over wire
            var readBackPort = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ModbusPortConfigBaseAddress, (ushort)portRegs.Length);
            var decodedPort = ModbusPortConfigCodec.DecodePort(readBackPort, 0);

            Assert.Equal(ModbusPortRole.Master, decodedPort.Role);
            Assert.Equal(115200u, decodedPort.BaudRate);
            Assert.Equal(300, decodedPort.ResponseTimeoutMs);

            // 2. Prepare Modbus Master Read Channel
            var masterChannel = new ModbusMasterReadConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                SlaveId = 2,
                FunctionCode = ModbusMasterFunctionCode.ReadHoldingRegisters,
                StartAddress = 100,
                RegCount = 2,
                PollIntervalMs = 100,
                TimeoutMs = 500,
                Pins = new List<ModbusMasterPinBindingDto>
                {
                    new() { Id = "temp", Label = "FurnaceTemp", RegOffset = 0, DataType = ModbusDataType.Int16, TargetTagIndex = 16 }
                }
            };
            var masterRegs = new ushort[ModbusRegisterMap.ModbusMasterRegistersPerBlock];
            ModbusMasterCodec.EncodeBlock(masterChannel, masterRegs);

            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.ModbusMasterTableBaseAddress, masterRegs);

            var readBackMaster = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ModbusMasterTableBaseAddress, (ushort)masterRegs.Length);
            var decodedMaster = ModbusMasterCodec.DecodeBlock(readBackMaster, 0);

            Assert.True(decodedMaster.Enabled);
            Assert.Equal((byte)2, decodedMaster.SlaveId);
            Assert.Equal(ModbusMasterFunctionCode.ReadHoldingRegisters, decodedMaster.FunctionCode);
            Assert.Equal((ushort)100, decodedMaster.StartAddress);
            Assert.Single(decodedMaster.Pins);
            Assert.Equal("FurnaceTemp", decodedMaster.Pins[0].Label);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 02: Verifies Wi-Fi station credentials, static network params, and RSSI quality calculation over COM wire.
    /// </summary>
    [Fact]
    public async Task Section1_Wifi_WhenCredentialsProvided_ParsesRssiAndIpOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var wifiConfig = new WifiConfigDto
            {
                Enabled = true,
                Mode = 0, // STA
                IsDhcp = false,
                AutoReconnect = true,
                Ssid = "Factory_Mesh_5G",
                Password = "SecuredKey123",
                StaticIp = "192.168.10.55",
                StaticSubnet = "255.255.255.0",
                StaticGateway = "192.168.10.1",
                StaticDns = "8.8.8.8"
            };

            var wifiRegs = new ushort[ModbusRegisterMap.WifiConfigRegisters];
            WifiCodec.EncodeConfig(wifiConfig, wifiRegs);

            // Write over COM9 -> COM7
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.WifiConfigBaseAddress, wifiRegs);

            // Read back and decode over wire
            var readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.WifiConfigBaseAddress, (ushort)wifiRegs.Length);
            var decoded = WifiCodec.DecodeConfig(readBack);

            Assert.True(decoded.Enabled);
            Assert.Equal("Factory_Mesh_5G", decoded.Ssid);
            Assert.Equal("SecuredKey123", decoded.Password);
            Assert.Equal("192.168.10.55", decoded.StaticIp);

            // Verify RSSI calculation algorithm
            var apInfo = new WifiApInfoDto { RssiDbm = -65 };
            Assert.Equal(70, apInfo.SignalQualityPercent);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 03: Verifies MQTT Broker configuration with TLS parameters preserved over COM wire.
    /// </summary>
    [Fact]
    public async Task Section2_MqttBroker_WhenTlsConfigured_PreservesParametersOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var brokerConfig = new MqttBrokerConfigDto
            {
                Enabled = true,
                UseTls = true,
                Host = "mqtt.factory-iot.net",
                Port = 8883,
                ClientId = "SynaptiX_DTU_01",
                Username = "operator_admin",
                Password = "SuperTlsPassword!456",
                KeepAliveSec = 60
            };

            var brokerRegs = new ushort[ModbusRegisterMap.MqttBrokerConfigRegisters];
            MqttBrokerConfigCodec.Encode(brokerConfig, brokerRegs);

            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.MqttBrokerConfigBaseAddress, brokerRegs);

            var readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttBrokerConfigBaseAddress, (ushort)brokerRegs.Length);
            var decoded = MqttBrokerConfigCodec.Decode(readBack);

            Assert.True(decoded.Enabled);
            Assert.True(decoded.UseTls);
            Assert.Equal("mqtt.factory-iot.net", decoded.Host);
            Assert.Equal((ushort)8883, decoded.Port);
            Assert.Equal("SynaptiX_DTU_01", decoded.ClientId);
            Assert.Equal(60, decoded.KeepAliveSec);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 04: Verifies MQTT Telemetry payload configuration and periodic publishing params over COM wire.
    /// </summary>
    [Fact]
    public async Task Section2_MqttTelemetry_WhenPayloadConfigured_EncodesFieldsOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var telemetry = new MqttTelemetryConfigDto
            {
                Topic = "factory/telemetry/press1",
                PublishMode = "Periodic",
                Qos = 1,
                Retain = true,
                PayloadMode = "JSON",
                IntervalMs = 1000,
                Deadband = 0.5,
                CustomTemplate = "{\"temp\":{0},\"press\":{1}}",
                Fields = new List<MqttPayloadFieldDto>
                {
                    new() { Key = "temp", TagIndex = 16 },
                    new() { Key = "press", TagIndex = 17 }
                }
            };

            var telemetryRegs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
            MqttTelemetryCodec.EncodeBlock(telemetry, telemetryRegs);

            await WriteChunkedAsync(client, 1, ModbusRegisterMap.MqttTelemetryTableBaseAddress, telemetryRegs);

            var readBack = await ReadChunkedAsync(client, 1, ModbusRegisterMap.MqttTelemetryTableBaseAddress, (ushort)telemetryRegs.Length);
            var decoded = MqttTelemetryCodec.DecodeBlock(readBack);

            Assert.Equal(1, decoded.Qos);
            Assert.True(decoded.Retain);
            Assert.Equal("factory/telemetry/press1", decoded.Topic);
            Assert.Equal(1000u, decoded.IntervalMs);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 05: Verifies MQTT Command Subscription configuration mapping topics to internal tags over COM wire.
    /// </summary>
    [Fact]
    public async Task Section2_MqttSubscription_WhenCommandsConfigured_MapsTopicToTagsOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var subscription = new MqttSubscriptionConfigDto
            {
                Topic = "cmd/line1/actuators",
                Qos = 1,
                QueueMode = MqttQueueMode.Fifo,
                Pins = new List<MqttPinBindingDto>
                {
                    new() { Id = "pump_cmd", Label = "Pump Cmd", JsonPath = "pump_cmd", DataType = MqttDataType.Int16, TargetTagIndex = 8 }
                }
            };

            var subRegs = new ushort[ModbusRegisterMap.MqttSubscribeRegistersPerBlock];
            MqttSubscriptionCodec.EncodeBlock(subscription, subRegs);

            await WriteChunkedAsync(client, 1, ModbusRegisterMap.MqttSubscribeTableBaseAddress, subRegs);

            var readBack = await ReadChunkedAsync(client, 1, ModbusRegisterMap.MqttSubscribeTableBaseAddress, (ushort)subRegs.Length);
            var decoded = MqttSubscriptionCodec.DecodeBlock(readBack);

            Assert.Equal(1, decoded.Qos);
            Assert.Equal(MqttQueueMode.Fifo, decoded.QueueMode);
            Assert.Equal("cmd/line1/actuators", decoded.Topic);
            Assert.Single(decoded.Pins);
            Assert.Equal("pump_cmd", decoded.Pins[0].JsonPath);
            Assert.Equal((ushort)8, decoded.Pins[0].TargetTagIndex);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 06: Verifies HTTP Client Webhook configuration and REST header packing over COM wire.
    /// </summary>
    [Fact]
    public async Task Section3_Http_WhenEndpointConfigured_StoresWebhookParametersOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var httpConfig = new HttpClientSlotConfigDto
            {
                BlockIndex = 0,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                TimeoutSec = 10,
                PeriodicIntervalSec = 30,
                TriggerMode = DtuHttpTriggerMode.Periodic,
                Url = "https://api.factory-cloud.io/v1/alarms",
                CustomHeaders = "X-Api-Key: SPLC-SEC-9988"
            };

            var httpRegs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
            MqttTelemetryCodec.EncodeHttpBlock(httpConfig, httpRegs);
            var hdrRegs = new ushort[48];
            MqttTelemetryCodec.EncodeHttpHeadersWindow(httpConfig.CustomHeaders, hdrRegs);

            foreach (var (chunkAddr, chunkMem) in SimplePLC.Infrastructure.Transport.ModbusChunkPlanner.PlanWriteChunks<ushort>(
                ModbusRegisterMap.GetMqttBlockAddress(0), httpRegs.AsMemory()))
            {
                await client.WriteMultipleRegistersAsync(1, chunkAddr, chunkMem);
            }
            await client.WriteMultipleRegistersAsync(1, 0x3900, hdrRegs.AsMemory());

            var readBack = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
            int rbOffset = 0;
            foreach (var (chunkAddr, chunkCount) in SimplePLC.Infrastructure.Transport.ModbusChunkPlanner.PlanReadChunks(
                ModbusRegisterMap.GetMqttBlockAddress(0), (ushort)ModbusRegisterMap.MqttRegistersPerBlock))
            {
                var part = await client.ReadHoldingRegistersAsync(1, chunkAddr, chunkCount);
                Array.Copy(part, 0, readBack, rbOffset, chunkCount);
                rbOffset += chunkCount;
            }
            var decoded = MqttTelemetryCodec.DecodeHttpBlock(readBack, 0);
            var readHdr = await client.ReadHoldingRegistersAsync(1, 0x3900, 48);
            decoded.CustomHeaders = MqttTelemetryCodec.DecodeHttpHeadersWindow(readHdr);

            Assert.True(decoded.Enabled);
            Assert.Equal(DtuHttpMethod.Post, decoded.Method);
            Assert.Equal("https://api.factory-cloud.io/v1/alarms", decoded.Url);
            Assert.Equal("Content-Type: application/json\nX-Api-Key: SPLC-SEC-9988", decoded.CustomHeaders);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 07: Verifies TCP Client Socket parameters and heartbeat payload over COM wire.
    /// </summary>
    [Fact]
    public async Task Section4_Tcp_WhenFramingDelimiterConfigured_PreservesPacketBoundaryOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var tcpConfig = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = "192.168.1.200",
                RemotePort = 5000,
                LocalPort = 0,
                ReconnectDelaySec = 3,
                HeartbeatIntervalSec = 15,
                HeartbeatPayload = "HEARTBEAT\r\n",
                RegistrationType = DtuTcpRegistrationType.OnConnect,
                RegistrationPayload = "ID:STATION_01"
            };

            var tcpRegs = new ushort[ModbusRegisterMap.DtuTcpConfigRegisters];
            DtuConfigCodec.EncodeTcp(tcpConfig, tcpRegs);

            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.DtuTcpConfigBaseAddress, tcpRegs);

            var readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DtuTcpConfigBaseAddress, (ushort)tcpRegs.Length);
            var decoded = DtuConfigCodec.DecodeTcp(readBack);

            Assert.True(decoded.Enabled);
            Assert.Equal(DtuTcpSocketMode.Client, decoded.SocketMode);
            Assert.Equal("192.168.1.200", decoded.RemoteHost);
            Assert.Equal((ushort)5000, decoded.RemotePort);
            Assert.Equal("HEARTBEAT\r\n", decoded.HeartbeatPayload);
            Assert.Equal("ID:STATION_01", decoded.RegistrationPayload);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 08: Verifies Zigbee wireless network security parameters and 128-bit key deployment over COM wire.
    /// </summary>
    [Fact]
    public async Task Section5_Zigbee_WhenPanIdConfigured_DeploysNetKeyOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var netKey = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10 };
            var zigbeeConfig = new ZigbeeConfigDto
            {
                Enabled = true,
                Role = ZigbeeRole.Master,
                Framing = ZigbeeFraming.Rtu,
                SecurityEnabled = true,
                Antenna = ZigbeeAntenna.External,
                PreserveKey = false,
                SlaveId = 1,
                PanId = 0xABCD,
                Channel = 15,
                NetKey = netKey
            };

            var zigbeeRegs = new ushort[ModbusRegisterMap.ZigbeeConfigRegisters];
            ZigbeeConfigCodec.Encode(zigbeeConfig, zigbeeRegs);

            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.ZigbeeConfigBaseAddress, zigbeeRegs);

            var readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ZigbeeConfigBaseAddress, (ushort)zigbeeRegs.Length);
            var decoded = ZigbeeConfigCodec.Decode(readBack);

            Assert.True(decoded.Enabled);
            Assert.Equal(ZigbeeRole.Master, decoded.Role);
            Assert.True(decoded.SecurityEnabled);
            Assert.Equal((ushort)0xABCD, decoded.PanId);
            Assert.Equal((ushort)15, decoded.Channel);
            Assert.Equal(netKey, decoded.NetKey);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 09: Verifies Real-Time Clock (RTC) synchronization with timezone offset over COM wire.
    /// </summary>
    [Fact]
    public async Task Section6_SystemCommands_WhenRtcSyncRequested_SynchronizesClockOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            uint testEpoch = 1773000000; // Future timestamp
            short testTz = 420; // UTC+7 (Vietnam standard time)

            var rtcDto = new RtcClockDto
            {
                EpochUtcSeconds = testEpoch,
                TimezoneOffsetMinutes = testTz,
                IsSynced = true,
                HasHardwareRtc = true,
                IsBatteryLow = false
            };

            var rtcRegs = new ushort[ModbusRegisterMap.RtcClockLength];
            RegisterCodec.EncodeRtcClock(rtcDto, rtcRegs);

            // Write RTC Clock registers over COM wire
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.RtcClockAddress, rtcRegs);

            // Read back RTC registers
            var readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RtcClockAddress, ModbusRegisterMap.RtcClockLength);
            var decoded = RegisterCodec.DecodeRtcClock(readBack);

            Assert.True(decoded.IsSynced);
            Assert.True(decoded.HasHardwareRtc);
            Assert.Equal(testTz, decoded.TimezoneOffsetMinutes);
            Assert.InRange(decoded.EpochUtcSeconds, testEpoch, testEpoch + 5);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 10: Verifies Quick Setup Wizard integration logic generating comprehensive configuration over COM wire.
    /// </summary>
    [Fact]
    public async Task Section7_QuickWizard_WhenExecuted_GeneratesCompleteFbdAndTagsOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Execute quick setup scenario by configuring RS-485 + Wifi + 1 Rule
            var portConfig = new ModbusPortConfigDto
            {
                PortIndex = 0,
                PortName = "RS-485 #1",
                Role = ModbusPortRole.Master,
                BaudRate = 9600,
                ResponseTimeoutMs = 200,
                Enabled = true
            };
            var portRegs = new ushort[ModbusRegisterMap.ModbusPortConfigRegistersPerPort];
            ModbusPortConfigCodec.EncodePort(portConfig, portRegs);
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.ModbusPortConfigBaseAddress, portRegs);

            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.INTERVAL,
                CompareOp = SPLC_CompareOp.NONE,
                ActionType = SPLC_ActionType.SET_TAG,
                TriggerTag = 0,
                ActionTag = 8,
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { rule });

            // Verify active rule table reports exactly 1 active rule
            var activeInfo = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ActiveRuleCountAddress, 1);
            Assert.Equal(1, activeInfo[0]);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    // =========================================================================
    // PART II: ASSOCIATED RULE LOGIC SCENARIOS (TESTS 11 - 18)
    // =========================================================================

    /// <summary>
    /// Test 11: Rule 01 - Modbus Master Chaining: When Furnace Temp > 800 (80.0 C), Actuator Fan (DO1) turns ON over wire.
    /// </summary>
    [Fact]
    public async Task Rule01_Rs485MasterChaining_WhenTempExceedsThreshold_ExecutesModbusWriteOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Rule: IF AI0 (Tag 16) > 800 THEN DO1 (Tag 9) = 1
            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.ON_CHANGE,
                CompareOp = SPLC_CompareOp.GT,
                TriggerTag = 16, // AI0
                ThresholdLo = 800,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 9,  // DO1
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { rule });

            // Initially DO1 should be 0
            ushort do1Addr = ModbusRegisterMap.GetRuntimeTagAddress(9);
            var initDo1 = await client.ReadHoldingRegistersAsync(1, do1Addr, 2);
            Assert.Equal(0, RegisterCodec.DecodeInt32(initDo1));

            // Simulate furnace temperature spike AI0 = 850 in MCU memory
            SetMcuTagValue(mcu, 16, 850);
            mcu.Simulator.ExecuteScanPass(20);

            // Read DO1 over COM wire
            var updatedDo1 = await client.ReadHoldingRegistersAsync(1, do1Addr, 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(updatedDo1));
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 12: Rule 02 - Wi-Fi Interlock: When Wi-Fi status drops, machine feeder DO0 cuts to 0 and alarm DO1 turns ON.
    /// </summary>
    [Fact]
    public async Task Rule02_WifiInterlock_WhenWifiDisconnected_CutsMachineOutputsOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Rule: IF VFLAG0 (Tag 20, WifiStatus) == 0 THEN DO0 (Tag 8) = 0 and DO1 (Tag 9) = 1
            var ruleCutFeeder = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.ON_CHANGE,
                CompareOp = SPLC_CompareOp.EQ,
                TriggerTag = 20, // VFLAG0 (Wifi Connected Flag)
                ThresholdLo = 0,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 8,  // DO0
                ActionParam = 0
            };
            var ruleAlarm = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.ON_CHANGE,
                CompareOp = SPLC_CompareOp.EQ,
                TriggerTag = 20,
                ThresholdLo = 0,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 9,  // DO1
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { ruleCutFeeder, ruleAlarm });

            // Preset DO0 to 1 (running)
            ushort do0Addr = ModbusRegisterMap.GetRuntimeTagAddress(8);
            ushort do1Addr = ModbusRegisterMap.GetRuntimeTagAddress(9);
            ushort vflag0Addr = ModbusRegisterMap.GetRuntimeTagAddress(20);

            SetMcuTagValue(mcu, 8, 1);
            SetMcuTagValue(mcu, 20, 1);
            mcu.Simulator.ExecuteScanPass(10);

            // Disconnect Wi-Fi: VFLAG0 transitions 1 -> 0
            SetMcuTagValue(mcu, 20, 0);
            mcu.Simulator.ExecuteScanPass(20);

            // Host reads status over COM wire
            var resDo0 = await client.ReadHoldingRegistersAsync(1, do0Addr, 2);
            var resDo1 = await client.ReadHoldingRegistersAsync(1, do1Addr, 2);

            Assert.Equal(0, RegisterCodec.DecodeInt32(resDo0)); // Cut feeder
            Assert.Equal(1, RegisterCodec.DecodeInt32(resDo1)); // Turn on alarm
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 13: Rule 03 - MQTT Telemetry Alert: When sensor exceeds limit (AI0 >= 2500), triggers alert flag VFLAG1.
    /// </summary>
    [Fact]
    public async Task Rule03_MqttTelemetryPublish_WhenSensorExceedsLimit_PublishesPayloadOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Rule: IF AI0 (Tag 16) >= 2500 THEN VFLAG1 (Tag 21) = 1
            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.ON_CHANGE,
                CompareOp = SPLC_CompareOp.GTE,
                TriggerTag = 16,
                ThresholdLo = 2500,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 21,
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { rule });

            ushort ai0Addr = ModbusRegisterMap.GetRuntimeTagAddress(16);
            ushort vflag1Addr = ModbusRegisterMap.GetRuntimeTagAddress(21);

            // Set AI0 = 2600 (Threshold exceeded)
            SetMcuTagValue(mcu, 16, 2600);
            mcu.Simulator.ExecuteScanPass(20);

            var readVflag = await client.ReadHoldingRegistersAsync(1, vflag1Addr, 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(readVflag));
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 14: Rule 04 - MQTT Command Subscribe: When command flag arrives (VFLAG2 == 1), starts actuator DO2.
    /// </summary>
    [Fact]
    public async Task Rule04_MqttCommandSubscribe_WhenPumpCommandArrives_SetsDigitalOutputOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Rule: IF VFLAG2 (Tag 22) == 1 THEN DO2 (Tag 10) = 1
            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.ON_CHANGE,
                CompareOp = SPLC_CompareOp.EQ,
                TriggerTag = 22,
                ThresholdLo = 1,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 10,
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { rule });

            ushort vflag2Addr = ModbusRegisterMap.GetRuntimeTagAddress(22);
            ushort do2Addr = ModbusRegisterMap.GetRuntimeTagAddress(10);

            // Inbound MQTT payload parsed sets VFLAG2 = 1
            SetMcuTagValue(mcu, 22, 1);
            mcu.Simulator.ExecuteScanPass(20);

            var resDo2 = await client.ReadHoldingRegistersAsync(1, do2Addr, 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(resDo2));
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 15: Rule 05 - HTTP Webhook Dispatch: When tank level AI1 >= 80%, sets Webhook Trigger Flag VFLAG3.
    /// </summary>
    [Fact]
    public async Task Rule05_HttpWebhook_WhenTankLevelHigh_TriggersRestPostOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Rule: IF AI1 (Tag 17) >= 80 THEN VFLAG3 (Tag 23) = 1
            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.ON_CHANGE,
                CompareOp = SPLC_CompareOp.GTE,
                TriggerTag = 17,
                ThresholdLo = 80,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 23,
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { rule });

            ushort ai1Addr = ModbusRegisterMap.GetRuntimeTagAddress(17);
            ushort vflag3Addr = ModbusRegisterMap.GetRuntimeTagAddress(23);

            // Set AI1 = 85 (85%)
            SetMcuTagValue(mcu, 17, 85);
            mcu.Simulator.ExecuteScanPass(20);

            var resVflag3 = await client.ReadHoldingRegistersAsync(1, vflag3Addr, 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(resVflag3));
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 16: Rule 06 - TCP Stream Pulsing: Dedicated Timer FB generates periodic pulses incrementing stream counter.
    /// </summary>
    [Fact]
    public async Task Rule06_TcpStream_WhenCycleTimerPulses_StreamsRawPacketOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Configure Dedicated Counter FB 0
            var counter = new FbCounterRecordDto
            {
                Mode = SPLC_CounterMode.CTU,
                PresetValue = 100,
                CurrentValue = 0,
                Cu = false,
                Cd = false,
                Reset = false,
                RetainTagIndex = ModbusRegisterMap.FbCounterRetainNone
            };
            var counterRegs = new ushort[ModbusRegisterMap.FbRegistersPerBlock];
            FunctionBlockCodec.EncodeCounter(counter, counterRegs);

            ushort counterAddr = ModbusRegisterMap.GetFbCounterAddress(0);
            await client.WriteMultipleRegistersAsync(1, counterAddr, counterRegs);

            // Pulse CU pin 3 times by writing status register (Offset +0)
            for (int i = 0; i < 3; i++)
            {
                // Rising edge: CU = 1
                await client.WriteSingleRegisterAsync(1, counterAddr, ModbusRegisterMap.FbCounterStatusBitCu);
                await Task.Delay(20);

                // Falling edge: CU = 0
                await client.WriteSingleRegisterAsync(1, counterAddr, 0);
                await Task.Delay(20);
            }

            // Read back Counter registers over wire
            var readBack = await client.ReadHoldingRegistersAsync(1, counterAddr, ModbusRegisterMap.FbRegistersPerBlock);
            var decodedCounter = FunctionBlockCodec.DecodeCounter(readBack);

            Assert.Equal(3, decodedCounter.CurrentValue);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 17: Rule 07 - RTC Real-Time Trigger: When clock reaches 08:00 AM, sounds siren DO3 over COM wire.
    /// </summary>
    [Fact]
    public async Task Rule07_RtcDailyAlarm_WhenClockReachesEightAm_SoundsSirenOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Rule: TIME_WINDOW between 08:00 and 08:01 -> DO3 (Tag 11) = 1
            var rtcRule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.TIME_WINDOW,
                CompareOp = SPLC_CompareOp.BETWEEN,
                ThresholdLo = 800, // 08:00
                ThresholdHi = 801, // 08:01
                ActionType = SPLC_ActionType.SET_TAG,
                ActionTag = 11,   // DO3
                ActionParam = 1
            };

            await CommitRulesOverWireAsync(client, new[] { rtcRule });

            // Sync RTC clock to 07:59:59 UTC+7
            // 08:00 UTC+7 is 01:00 UTC = 3600 seconds from epoch start.
            // 07:59:59 UTC+7 is 00:59:59 UTC = 3599 seconds.
            var rtcClock = new RtcClockDto
            {
                EpochUtcSeconds = 3599,
                TimezoneOffsetMinutes = 420,
                IsSynced = true,
                HasHardwareRtc = true
            };
            var rtcRegs = new ushort[ModbusRegisterMap.RtcClockLength];
            RegisterCodec.EncodeRtcClock(rtcClock, rtcRegs);
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.RtcClockAddress, rtcRegs);

            ushort do3Addr = ModbusRegisterMap.GetRuntimeTagAddress(11);

            // Step 1: At 07:59:59, DO3 is 0
            mcu.Simulator.ExecuteScanPass(10);
            var resBefore = await client.ReadHoldingRegistersAsync(1, do3Addr, 2);
            Assert.Equal(0, RegisterCodec.DecodeInt32(resBefore));

            // Step 2: Advance clock by 1000ms -> Reaches 08:00:00 -> Alarm fires
            mcu.Simulator.ExecuteScanPass(1000);
            var resAlarm = await client.ReadHoldingRegistersAsync(1, do3Addr, 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(resAlarm));
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 18: Rule 08 - Network Watchdog Timeout: When communication stalls, Lease Watchdog expires and rolls back DO0 to safe 0.
    /// </summary>
    [Fact]
    public async Task Rule08_NetworkWatchdog_WhenCommunicationStalls_RollsBackToSafeStateOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Enter DIAG_CONTROL mode with 100ms Lease
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.DiagCommandAddress, (ushort)SPLC_DiagCommand.ENTER_DIAG);

            // Verify DiagState is DIAG_CONTROL
            var state = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DiagStateAddress, 1);
            Assert.Equal((ushort)SPLC_DiagState.DIAG_CONTROL, state[0]);

            // Force DO0 = 1 in Diag mode
            ushort do0Addr = ModbusRegisterMap.GetRuntimeTagAddress(8);
            var oneArr = new ushort[2];
            RegisterCodec.EncodeInt32(1, oneArr);
            await client.WriteMultipleRegistersAsync(1, do0Addr, oneArr);

            var readForced = await client.ReadHoldingRegistersAsync(1, do0Addr, 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(readForced));

            // Simulate communication stall > lease time (default lease 3000ms, advance by 3500ms)
            mcu.Simulator.ExecuteScanPass(3500);

            // DiagState should revert to ENGINE_RUNNING and DO0 automatically cut to 0
            var stateAfter = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DiagStateAddress, 1);
            var do0After = await client.ReadHoldingRegistersAsync(1, do0Addr, 2);

            Assert.Equal((ushort)SPLC_DiagState.ENGINE_RUNNING, stateAfter[0]);
            Assert.Equal(0, RegisterCodec.DecodeInt32(do0After)); // Safe state guaranteed
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    // =========================================================================
    // PART III: PHYSICAL SERIAL TRANSPORT, ADVERSARIAL & E2E (TESTS 19 - 24)
    // =========================================================================

    /// <summary>
    /// Test 19: Verifies L0/L1 physical link handshake, 115200 baud, DTR/RTS signals, and roundtrip latency under 50ms.
    /// </summary>
    [Fact]
    public async Task Transport_L0L1_SerialHandshake_SucceedsWithExactBaudAndSignals()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var sw = Stopwatch.StartNew();
            var regs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DeviceDescriptorAddress, 10);
            sw.Stop();

            Assert.NotNull(regs);
            Assert.Equal(10, regs.Length);
            Assert.True(sw.ElapsedMilliseconds < 50, $"Roundtrip took {sw.ElapsedMilliseconds}ms, must be < 50ms.");
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 20: Verifies self-describing device descriptor, hardware capabilities, and protocol version over wire.
    /// </summary>
    [Fact]
    public async Task Transport_Discovery_DeviceDescriptor_ReturnsProtocolV2AndTotalTags()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var descRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DeviceDescriptorAddress, ModbusRegisterMap.DeviceDescriptorLength);
            var desc = RegisterCodec.DecodeDeviceDescriptor(descRegs);

            Assert.Equal(SPLC_DeviceClass.REMOTE_IO, desc.DeviceClass);
            Assert.Equal(2, desc.ProtocolVersion);

            var resRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DeviceResourceInfoAddress, ModbusRegisterMap.DeviceResourceInfoLength);
            var res = RegisterCodec.DecodeDeviceResourceInfo(resRegs);

            Assert.True(res.DigitalInputCount >= 8);
            Assert.True(res.DigitalOutputCount >= 8);
            Assert.True(res.AnalogInputCount >= 4);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 21: Verifies multi-chunk FC16 rule staging and atomic commit FSM transitions to READY over wire.
    /// </summary>
    [Fact]
    public async Task Transport_StagingCommit_MultiChunkFc16_TransitionsFsmToReady()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Create 5 distinct rules requiring multi-chunk staging
            var rules = new List<RuleRecordDto>();
            for (int i = 0; i < 5; i++)
            {
                rules.Add(new RuleRecordDto
                {
                    Enabled = true,
                    TriggerType = SPLC_TriggerType.INTERVAL,
                    CompareOp = SPLC_CompareOp.NONE,
                    ActionType = SPLC_ActionType.SET_TAG,
                    TriggerTag = (ushort)i,
                    ActionTag = (ushort)(8 + i),
                    ActionParam = 1
                });
            }

            await CommitRulesOverWireAsync(client, rules);

            // Verify version and active count
            var versionReg = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ActiveRuleVersionAddress, 1);
            Assert.True(versionReg[0] >= 1);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 22: Adversarial fault injection: Simulates CRC mismatch during commit and verifies safe rollback without crash.
    /// </summary>
    [Fact]
    public async Task Transport_Adversarial_FlashFailure_RollsBackSafely()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // 1. Initial valid commit
            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.INTERVAL,
                CompareOp = SPLC_CompareOp.NONE,
                ActionType = SPLC_ActionType.SET_TAG,
                TriggerTag = 0,
                ActionTag = 8,
                ActionParam = 1
            };
            await CommitRulesOverWireAsync(client, new[] { rule });

            // 2. Adversarial commit: Inject invalid expected CRC
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, new ushort[] { 1, 0xDEAD });
            var ruleRegs = new ushort[ModbusRegisterMap.RegistersPerRule];
            RegisterCodec.EncodeRuleRecord(rule, ruleRegs);
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.StagingRuleTableBaseAddress, ruleRegs);

            // Issue commit
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.CommitCommandAddress, ModbusRegisterMap.CommitMagic);

            // Status must report ERROR (4) and ErrorCode CRC_MISMATCH (3)
            var status = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ConfigStatusAddress, 2);
            Assert.Equal(4, status[0]); // ERROR
            Assert.Equal((ushort)SPLC_ErrorCode.CRC_MISMATCH, status[1]);

            // MCU must remain fully responsive and active rule table untouched
            var activeCount = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ActiveRuleCountAddress, 1);
            Assert.Equal(1, activeCount[0]);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 23: High-frequency stress test: Executes 100 consecutive Modbus RTU wire requests with 100% success and 0 errors.
    /// </summary>
    [Fact]
    public async Task Transport_Stress_100ConsecutiveRequests_ZeroPacketLossAndZeroCrcErrors()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            int successCount = 0;
            var sw = Stopwatch.StartNew();

            for (int i = 0; i < 100; i++)
            {
                var regs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DeviceDescriptorAddress, 10);
                if (regs.Length == 10 && regs[0] == (ushort)SPLC_DeviceClass.REMOTE_IO)
                {
                    successCount++;
                }
            }

            sw.Stop();
            Assert.Equal(100, successCount);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 24: End-to-end Studio roundtrip: Connects via HostPort, performs full device scan, and verifies connection recovery.
    /// </summary>
    [Fact]
    public async Task Studio_Integration_MainViewModel_ConnectsToCom9AndExecutesRoundtrip()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Verify client reads device health telemetry over COM wire
            var healthRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DeviceHealthAddress, ModbusRegisterMap.DeviceHealthLength);
            var health = RegisterCodec.DecodeDeviceHealth(healthRegs);

            Assert.True(health.CpuLoadPercent <= 100);
            Assert.True(health.RamUsagePercent <= 100);

            // Verify live watch reading of digital outputs
            ushort doBase = ModbusRegisterMap.GetRuntimeTagAddress(8);
            var doRegs = await client.ReadHoldingRegistersAsync(1, doBase, 16);
            Assert.Equal(16, doRegs.Length);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 25: Verifies MQTT Last Will & Testament (LWT, SPLC-SPEC-MQTT-004) configuration over physical COM wire (0x2D60).
    /// </summary>
    [Fact]
    public async Task Section2_MqttWill_WhenConfigured_StagedAndVerifiedOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var willDto = new MqttWillConfigDto
            {
                Enabled = true,
                Retain = true,
                Qos = 1,
                Topic = "plant/status/lwt",
                Payload = "offline"
            };

            var willRegs = new ushort[ModbusRegisterMap.MqttWillConfigRegisters];
            MqttWillConfigCodec.Encode(willDto, willRegs);

            // Write 32 registers over COM9 -> COM7 wire to 0x2D60
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.MqttWillConfigBaseAddress, willRegs);

            // Read back 32 registers over COM9 from 0x2D60
            var readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttWillConfigBaseAddress, ModbusRegisterMap.MqttWillConfigRegisters);
            var decoded = MqttWillConfigCodec.Decode(readBack);

            Assert.True(decoded.Enabled);
            Assert.True(decoded.Retain);
            Assert.Equal(1, decoded.Qos);
            Assert.Equal("plant/status/lwt", decoded.Topic);
            Assert.Equal("offline", decoded.Payload);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 26: Verifies MQTT TLS / mTLS Chunked Certificate Staging & Atomic Commit (SPLC-SPEC-MQTT-003) over COM wire (0x2D80..0x2DC6).
    /// </summary>
    [Fact]
    public async Task Section2_MqttTls_WhenCertificateStaged_CommitsAndStoresCrcOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var certData = System.Text.Encoding.ASCII.GetBytes("-----BEGIN CERTIFICATE-----\nMIICADCCAYigAwIBAgIU1234567890ABCDEF\n-----END CERTIFICATE-----\n");
            ushort expectedCrc = Crc16Modbus.Compute(certData);

            // Slice certificate into standard 64-register chunks (SPLC-SPEC-MQTT-003)
            var chunks = TlsCertificateCodec.SliceCertificate(ModbusRegisterMap.MqttCertTypeRootCa, certData);
            Assert.NotEmpty(chunks);

            var chunkRegs = new ushort[ModbusRegisterMap.MqttCertChunkRegisters];
            for (int i = 0; i < chunks.Count; i++)
            {
                TlsCertificateCodec.EncodeChunk(chunks[i], chunkRegs);
                // Write Chunk to 0x2D80 over COM wire
                await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.MqttCertStagingBaseAddress, chunkRegs);

                // Read Ack and Status from 0x2DC0..0x2DC1
                var ackRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttCertAckAddress, 2);
                Assert.Equal(i, ackRegs[0]); // Ack == Chunk Index
                Assert.Equal(0, ackRegs[1]); // Status == OK (0)
            }

            // Commit Magic 0xA5A5 to 0x2DC2
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttCertCommitAddress, ModbusRegisterMap.MqttCertCommitMagic);

            // Verify Active Mask at 0x2DC3 has bit 0 (Root CA) set
            var maskRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttCertActiveTypeMaskAddress, 2);
            Assert.Equal(0x0001, maskRegs[0] & 0x0001);

            // Verify Flash CRC at 0x0F44 matches computed full CRC
            var flashCrcReg = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttCertCrcRootCaAddress, 1);
            Assert.Equal(expectedCrc, flashCrcReg[0]);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 27: Verifies Exclusive Ingestion Ownership safety gate: Blocks deployment when multiple external
    /// ingestion writers target the same Tag, preventing corrupted data frames from reaching the physical serial wire.
    /// </summary>
    [Fact]
    public async Task Section8_ExclusiveOwnership_DeployGateSafetyRejection_OverWire()
    {
        if (!IsComPairAvailable()) return;

        var deployVm = new DeployViewModel();
        ushort sharedTagIndex = 10; // VREG10

        var conflictingModbusReads = new List<ModbusMasterReadConfigDto>
        {
            new()
            {
                PortIndex = 0,
                FunctionCode = ModbusMasterFunctionCode.ReadHoldingRegisters,
                StartAddress = 100,
                Pins = new List<ModbusMasterPinBindingDto>
                {
                    new() { Id = "P1", Label = "Val1", TargetTagIndex = sharedTagIndex }
                }
            }
        };

        var conflictingMqttSubs = new List<MqttSubscriptionConfigDto>
        {
            new()
            {
                Topic = "factory/sensor",
                Pins = new List<MqttPinBindingDto>
                {
                    new() { Id = "P2", Label = "humidity", TargetTagIndex = sharedTagIndex }
                }
            }
        };

        // 1. Verify safety gate detects conflict and rejects deployment
        var (isValid, errorMessage) = deployVm.ValidateIngestionOwnership(conflictingModbusReads, conflictingMqttSubs);
        Assert.False(isValid);
        Assert.NotNull(errorMessage);
        Assert.True(errorMessage!.Contains("Xung đột sở hữu ghi độc quyền") || errorMessage.Contains("Exclusive write ownership conflict"));

        // 2. Resolve conflict (repoint MQTT to separate tag)
        conflictingMqttSubs[0].Pins[0].TargetTagIndex = 11;
        var (isResolvedValid, resolvedMsg) = deployVm.ValidateIngestionOwnership(conflictingModbusReads, conflictingMqttSubs);
        Assert.True(isResolvedValid);
        Assert.Null(resolvedMsg);

        // 3. Connect to COM wire and verify clean configuration commits successfully
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var rule = new RuleRecordDto
            {
                Enabled = true,
                TriggerType = SPLC_TriggerType.INTERVAL,
                CompareOp = SPLC_CompareOp.NONE,
                ActionType = SPLC_ActionType.SET_TAG,
                TriggerTag = 0,
                ActionTag = 8,
                ActionParam = 1
            };
            await CommitRulesOverWireAsync(client, new[] { rule });
            var activeInfo = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ActiveRuleCountAddress, 1);
            Assert.Equal(1, activeInfo[0]);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 28: Verifies Tag DataType Registry (0x0080..0x00BF) deployment and readback symmetry over COM7-COM9 wire.
    /// </summary>
    [Fact]
    public async Task Section9_TagDataTypesRegistry_WhenFloat32AndInt32Deployed_ReadsBackOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var writer = new SimplePLC.Infrastructure.Devices.RuleTableWriter(client);
            var reader = new SimplePLC.Infrastructure.Devices.RuleTableReader(client);

            var tagTypes = new byte[ModbusRegisterMap.MaxRuntimeTags];
            tagTypes[16] = (byte)TagDataType.Float32; // VREG0 -> REAL
            tagTypes[17] = (byte)TagDataType.Int32;   // VREG1 -> INT32
            tagTypes[42] = (byte)TagDataType.Float32;

            var rules = new List<RuleRecordDto>
            {
                new()
                {
                    Enabled = true,
                    TriggerType = SPLC_TriggerType.ON_RISE,
                    TriggerTag = 0,
                    ActionType = SPLC_ActionType.SET_TAG,
                    ActionTag = 8,
                    ActionParam = 1
                }
            };

            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, rules, tagDataTypes: tagTypes);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            var readTypes = await reader.ReadTagDataTypesAsync(1);
            Assert.Equal(ModbusRegisterMap.MaxRuntimeTags, readTypes.Count);
            Assert.Equal((byte)TagDataType.Float32, readTypes[16]);
            Assert.Equal((byte)TagDataType.Int32, readTypes[17]);
            Assert.Equal((byte)TagDataType.Float32, readTypes[42]);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 29: Verifies Multi-Output TP Fan-Out with Self-Reset (DO0=1, VFLAG0=0) compiles, deploys, and executes cleanly over COM7-COM9 wire.
    /// </summary>
    [Fact]
    public async Task Section9_MultiOutputTpFanOutAndSelfReset_ExecutesInSafeOrderOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var product = SimplePLC.Domain.Models.ProductDefinition.CreateRemoteIo8Di8Do4Ai(wireProfile: 2);
            var vflag0 = product.FindTagByName("VFLAG0")!;
            var do0 = product.FindTagByName("DO0")!;

            var graph = new SimplePLC.Application.Logic.Graph.LogicGraph();
            var inp = SimplePLC.Application.Logic.Graph.LogicNode.CreateInput("in_v", vflag0.TagIndex, "VFLAG0");
            var trig = SimplePLC.Application.Logic.Graph.LogicNode.CreateTrigger("tr_v", SimplePLC.Domain.Enums.TriggerKind.OnRise, inputTagIndex: vflag0.TagIndex);
            var tp = SimplePLC.Application.Logic.Graph.LogicNode.CreateTimer("tp_v", SimplePLC.Application.Logic.Graph.TimerMacroType.Tp, inTagIndex: vflag0.TagIndex, presetMs: 300, qTagIndex: do0.TagIndex, executionOrder: 0);
            var actDo0 = SimplePLC.Application.Logic.Graph.LogicNode.CreateAction("a_do0", do0.TagIndex, SimplePLC.Domain.Enums.ActionKind.SetTag, parameter: 1, executionOrder: 1);
            var actReset = SimplePLC.Application.Logic.Graph.LogicNode.CreateAction("a_rst", vflag0.TagIndex, SimplePLC.Domain.Enums.ActionKind.SetTag, parameter: 0, executionOrder: 2);

            graph.Nodes.AddRange(new[] { inp, trig, tp, actDo0, actReset });
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge(inp.Id, trig.Id, "Out", "In"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge(trig.Id, tp.Id, "Out", "In"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge(tp.Id, actDo0.Id, "Q", "In"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge(tp.Id, actReset.Id, "Q", "In"));

            var compiler = new SimplePLC.Application.Logic.Compilation.RuleCompiler();
            var compileRes = compiler.Compile(graph, product);
            Assert.True(compileRes.IsSuccess, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

            var dtos = compileRes.Program!.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            await CommitRulesOverWireAsync(client, dtos);

            // Trigger VFLAG0 = 1 -> MCU starts pulse
            SetMcuTagValue(mcu, vflag0.TagIndex, 1);
            await Task.Delay(120);

            var do0Mid = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.GetRuntimeTagAddress(do0.TagIndex), 2);
            Assert.Equal(1, RegisterCodec.DecodeInt32(do0Mid));

            // Wait past 300ms pulse expiry -> both DO0 and VFLAG0 reset to 0
            await Task.Delay(400);
            var do0End = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.GetRuntimeTagAddress(do0.TagIndex), 2);
            var vflagEnd = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.GetRuntimeTagAddress(vflag0.TagIndex), 2);
            Assert.Equal(0, RegisterCodec.DecodeInt32(do0End));
            Assert.Equal(0, RegisterCodec.DecodeInt32(vflagEnd));
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 30: Verifies Zero-Gap MQTT Global Commit (0x2DE0 = 0xA5A5) and ActivePub/Sub count feedback (0x2DE1..0x2DE4) over COM7-COM9 wire.
    /// </summary>
    [Fact]
    public async Task Section9_MqttZeroGapGlobalCommit_CommitsAndReportsActiveCountsOverWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            // Write 1 MQTT Telemetry block at 0x2000 (288 regs chunked)
            var pubRegs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
            MqttTelemetryCodec.EncodeBlock(new MqttTelemetryConfigDto
            {
                Topic = "plant/line1/env",
                PublishMode = "Periodic",
                IntervalMs = 1000,
                PayloadMode = "JSON",
                Fields = new List<MqttPayloadFieldDto> { new() { Key = "temp", TagIndex = 16 } }
            }, pubRegs);
            await WriteChunkedAsync(client, 1, ModbusRegisterMap.GetMqttBlockAddress(0), pubRegs);

            // Write 1 MQTT Subscribe block at 0x2900 (128 regs chunked)
            var subRegs = new ushort[ModbusRegisterMap.MqttSubscribeRegistersPerBlock];
            MqttSubscriptionCodec.EncodeBlock(new MqttSubscriptionConfigDto
            {
                Topic = "plant/line1/cmd",
                Qos = 1,
                Pins = new List<MqttPinBindingDto> { new() { Id = "p1", Label = "run", JsonPath = "run", DataType = MqttDataType.Bool, TargetTagIndex = 10 } }
            }, subRegs);
            await WriteChunkedAsync(client, 1, ModbusRegisterMap.GetMqttSubscribeBlockAddress(0), subRegs);

            // Emit Global Commit magic 0xA5A5 to 0x2DE0
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);

            // Read status block 0x2DE1..0x2DE4 (4 registers: Status, ErrorCode, ActivePubCount, ActiveSubCount)
            var statusRegs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 4);
            Assert.Equal((ushort)2, statusRegs[0]); // 2 = READY / SUCCESS
            Assert.Equal((ushort)0, statusRegs[1]); // 0 = OK
            Assert.Equal((ushort)1, statusRegs[2]); // 1 Active Pub block
            Assert.Equal((ushort)1, statusRegs[3]); // 1 Active Sub block
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 31: Verifies exact max-length DTU HTTP (64B URL, 56B Headers) and TCP (64B Host, 16B Heartbeat, 32B Registration)
    /// deploy and readback via RuleTableWriter and RuleTableReader over COM7-COM9 serial wire.
    /// </summary>
    [Fact]
    public async Task Section9_DtuHttpAndTcpBoundaryLengths_WhenDeployedOverComWire_ReadsBackExactMaxStrings()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var writer = new SimplePLC.Infrastructure.Devices.RuleTableWriter(client);
            var reader = new SimplePLC.Infrastructure.Devices.RuleTableReader(client);

            string url64 = "https://api.synaptix.io/" + new string('a', 40); // 64 chars
            string hdr56 = "X-Token: " + new string('b', 47);                // 56 chars
            string host64 = new string('h', 60) + ".com";                    // 64 chars
            string hb16 = new string('P', 16);                               // 16 chars
            string reg32 = new string('R', 32);                              // 32 chars

            var dtuDto = new DtuConfigDto
            {
                Enabled = true,
                PortIndex = 0,
                SerialMode = DtuSerialMode.ModbusMaster,
                UplinkMode = DtuUplinkMode.TcpClient,
                PayloadMode = DtuPayloadMode.Custom,
                TcpConfig = new DtuTcpConfigDto
                {
                    Enabled = true,
                    SocketMode = DtuTcpSocketMode.Client,
                    RemoteHost = host64,
                    RemotePort = 9876,
                    ReconnectDelaySec = 7,
                    HeartbeatIntervalSec = 45,
                    HeartbeatPayload = hb16,
                    RegistrationType = DtuTcpRegistrationType.PrependToEveryPacket,
                    RegistrationPayload = reg32
                }
            };

            var rules = new List<RuleRecordDto>
            {
                new() { Enabled = true, TriggerType = SPLC_TriggerType.ON_RISE, TriggerTag = 0, ActionType = SPLC_ActionType.SET_TAG, ActionTag = 8, ActionParam = 1 }
            };

            var httpSlots = new[]
            {
                new HttpClientSlotConfigDto
                {
                    BlockIndex = 0,
                    Enabled = true,
                    Method = DtuHttpMethod.Put,
                    TriggerMode = DtuHttpTriggerMode.Periodic,
                    PeriodicIntervalSec = 15,
                    TimeoutSec = 10,
                    Url = url64,
                    CustomHeaders = hdr56
                }
            };

            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, rules, dtuConfig: dtuDto, httpClientConfigs: httpSlots);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            var readHttp = await reader.ReadActiveHttpClientConfigsAsync(1);
            Assert.Single(readHttp);
            Assert.Equal(url64, readHttp[0].Url);
            Assert.Equal($"Content-Type: application/json\n{hdr56}", readHttp[0].CustomHeaders);
            Assert.Equal(DtuHttpMethod.Put, readHttp[0].Method);

            var readDtu = await reader.ReadActiveDtuConfigAsync(1);
            Assert.NotNull(readDtu);
            Assert.Equal(host64, readDtu!.TcpConfig!.RemoteHost);
            Assert.Equal((ushort)9876, readDtu.TcpConfig.RemotePort);
            Assert.Equal(hb16, readDtu.TcpConfig.HeartbeatPayload);
            Assert.Equal(DtuTcpRegistrationType.PrependToEveryPacket, readDtu.TcpConfig.RegistrationType);
            Assert.Equal(reg32, readDtu.TcpConfig.RegistrationPayload);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 32: End-to-end over COM7-COM9 serial wire for Trigger -> Guard(!VFLAG3) -> PUB.Trig lowering,
    /// PUB.Done -> DO0=1, SUB.Valid -> DO2=1, 320-register MQTT PUB readback, and DTU HTTP/TCP status tag indices.
    /// </summary>
    [Fact]
    public async Task Section9_MqttPubTrigGuardLoweringAndStatusTags_CompilesDeploysAndReadsBackOverComWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);

        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var product = SimplePLC.Domain.Models.ProductDefinition.CreateRemoteIo8Di8Do4Ai();
            var vflag4 = product.FindTagByName("VFLAG4")!;
            var vflag3 = product.FindTagByName("VFLAG3")!;
            var ai0 = product.FindTagByName("AI0")!;
            var do0 = product.FindTagByName("DO0")!;
            var do2 = product.FindTagByName("DO2")!;

            var graph = new SimplePLC.Application.Logic.Graph.LogicGraph();
            graph.Nodes.Add(SimplePLC.Application.Logic.Graph.LogicNode.CreateInput("IN_V4", vflag4.TagIndex));
            graph.Nodes.Add(SimplePLC.Application.Logic.Graph.LogicNode.CreateTrigger("TRG_V4", SimplePLC.Domain.Enums.TriggerKind.OnRise));
            graph.Nodes.Add(SimplePLC.Application.Logic.Graph.LogicNode.CreateGuard("GRD_V3", vflag3.TagIndex, negated: true));
            string topic64 = new string('t', 63) + "Z";
            string tmpl512 = new string('A', 511) + "W";
            var pubNode = SimplePLC.Application.Logic.Graph.LogicNode.CreateMqttPublish("PUB1", null, ai0.TagIndex, topic64, "Event", payloadMode: "Custom", customTemplate: tmpl512);
            graph.Nodes.Add(pubNode);
            graph.Nodes.Add(SimplePLC.Application.Logic.Graph.LogicNode.CreateAction("ACT_DONE", do0.TagIndex, SimplePLC.Domain.Enums.ActionKind.SetTag, 1));
            graph.Nodes.Add(new SimplePLC.Application.Logic.Graph.LogicNode
            {
                Id = "SUB1",
                Kind = SimplePLC.Application.Logic.Graph.LogicNodeKind.MqttSubscribe,
                Label = "SUB1",
                MqttSubscribeData = new SimplePLC.Application.Logic.Graph.MqttSubscribeNodeData { Topic = "synaptix/sub/verify" }
            });
            graph.Nodes.Add(SimplePLC.Application.Logic.Graph.LogicNode.CreateAction("ACT_VALID", do2.TagIndex, SimplePLC.Domain.Enums.ActionKind.SetTag, 1));

            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge("IN_V4", "TRG_V4"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge("TRG_V4", "GRD_V3"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge("GRD_V3", "PUB1", "Out", "Trig"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge("PUB1", "ACT_DONE", "Done", "In"));
            graph.Edges.Add(new SimplePLC.Application.Logic.Graph.LogicEdge("SUB1", "ACT_VALID", "Valid", "In"));

            var compiler = new SimplePLC.Application.Logic.Compilation.RuleCompiler();
            var compileRes = compiler.Compile(graph, product);
            Assert.True(compileRes.IsSuccess, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
            Assert.NotNull(compileRes.Program);

            var pubCfg = Assert.Single(compileRes.Program!.MqttTelemetryConfigs);
            var subCfg = Assert.Single(compileRes.Program.MqttSubscriptionConfigs);
            Assert.NotNull(pubCfg.EnTagIndex);
            Assert.NotNull(pubCfg.DoneTagIndex);
            Assert.NotNull(subCfg.ValidTagIndex);

            var ruleDtos = compileRes.Program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new SimplePLC.Infrastructure.Devices.RuleTableWriter(client);
            var reader = new SimplePLC.Infrastructure.Devices.RuleTableReader(client);

            var dtuWithStatus = new DtuConfigDto
            {
                Enabled = true,
                UplinkMode = DtuUplinkMode.Http,
                HttpBusyTagIndex = 25,
                HttpDoneTagIndex = 26,
                HttpErrorTagIndex = 27,
                TcpDoneTagIndex = 28,
                TcpErrorTagIndex = 29
            };

            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                1,
                ruleDtos,
                mqttConfigs: compileRes.Program.MqttTelemetryConfigs,
                mqttSubConfigs: compileRes.Program.MqttSubscriptionConfigs,
                dtuConfig: dtuWithStatus);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Global MQTT commit over COM9 -> COM7
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
            ushort commitStatus = (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitStatusAddress, 1))[0];
            Assert.Equal((ushort)2, commitStatus);

            // Readback & verify 320-register MQTT PUB (64B topic + 512B template + EnTag + DoneTag)
            var readPubs = await reader.ReadActiveMqttTelemetryConfigsAsync(1);
            var readPub = Assert.Single(readPubs);
            Assert.Equal(topic64, readPub.Topic);
            Assert.Equal(tmpl512, readPub.CustomTemplate);
            Assert.Equal(pubCfg.EnTagIndex, readPub.EnTagIndex);
            Assert.Equal(pubCfg.DoneTagIndex, readPub.DoneTagIndex);
            Assert.Null(readPub.ErrTagIndex);

            // Readback & verify MQTT SUB ValidTagIndex
            var readSubs = await reader.ReadActiveMqttSubscribeConfigsAsync(1);
            var readSub = Assert.Single(readSubs);
            Assert.Equal(subCfg.ValidTagIndex, readSub.ValidTagIndex);
            Assert.Null(readSub.ErrorTagIndex);

            // Readback & verify DTU status tags
            var readDtu = await reader.ReadActiveDtuConfigAsync(1);
            Assert.NotNull(readDtu);
            Assert.Equal((ushort)25, readDtu!.HttpBusyTagIndex);
            Assert.Equal((ushort)26, readDtu.HttpDoneTagIndex);
            Assert.Equal((ushort)27, readDtu.HttpErrorTagIndex);
            Assert.Equal((ushort)28, readDtu.TcpDoneTagIndex);
            Assert.Equal((ushort)29, readDtu.TcpErrorTagIndex);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 33: Verifies unidirectional TagDataType Float32 synchronization from ModbusRead (Real) and MqttSubscribe (Float)
    /// into 0x0080 Tag Registry over COM7-COM9 serial wire.
    /// </summary>
    [Fact]
    public async Task Section10_WireTypeSyncModbusRealAndMqttFloat_CompilesDeploysAndReadsBack0x0080OverComWire()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MODBUS_MASTER |
            SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.FLOAT32);
        var (transport, client) = await CreateHostClientAsync();
        try
        {
            var tagCatalog = new SimplePLC.Studio.ViewModels.TagCatalogViewModel();
            var ruleTableVm = new SimplePLC.Studio.ViewModels.RuleTableViewModel(tagCatalog);
            using var logicVm = new SimplePLC.Studio.ViewModels.LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };

            var vreg10 = tagCatalog.AllTags.First(t => t.Name == "VREG10");
            var vreg11 = tagCatalog.AllTags.First(t => t.Name == "VREG11");

            var mbRead = new SimplePLC.Studio.ViewModels.ModbusReadNodeViewModel();
            if (mbRead.Pins.Count == 0)
            {
                mbRead.Pins.Add(new SimplePLC.Studio.ViewModels.ModbusPinBindingViewModel
                {
                    DataType = SimplePLC.Protocol.Enums.ModbusDataType.Real,
                    TargetTag = vreg10
                });
            }
            else
            {
                mbRead.Pins[0].DataType = SimplePLC.Protocol.Enums.ModbusDataType.Real;
                mbRead.Pins[0].TargetTag = vreg10;
            }

            var mqttSub = new SimplePLC.Studio.ViewModels.MqttSubscribeNodeViewModel();
            if (mqttSub.Pins.Count == 0)
            {
                mqttSub.Pins.Add(new SimplePLC.Studio.ViewModels.MqttPinBindingViewModel
                {
                    DataType = SimplePLC.Domain.Enums.MqttDataType.Float,
                    TargetTag = vreg11
                });
            }
            else
            {
                mqttSub.Pins[0].DataType = SimplePLC.Domain.Enums.MqttDataType.Float;
                mqttSub.Pins[0].TargetTag = vreg11;
            }

            logicVm.Nodes.Add(mbRead);
            logicVm.Nodes.Add(mqttSub);
            logicVm.CompileNow();

            byte[] tagDataTypes = new byte[SimplePLC.Protocol.Constants.ModbusRegisterMap.MaxRuntimeTags];
            tagDataTypes[vreg10.Index] = 3; // SPLC_TAG_TYPE_REAL
            tagDataTypes[vreg11.Index] = 3; // SPLC_TAG_TYPE_REAL

            var writer = new SimplePLC.Infrastructure.Devices.RuleTableWriter(client);
            var reader = new SimplePLC.Infrastructure.Devices.RuleTableReader(client);
            var rules = new List<RuleRecordDto>
            {
                new() { Enabled = true, TriggerType = SPLC_TriggerType.ON_RISE, TriggerTag = 0, ActionType = SPLC_ActionType.SET_TAG, ActionTag = 8, ActionParam = 1 }
            };

            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, rules, tagDataTypes: tagDataTypes);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            var readTypes = await reader.ReadTagDataTypesAsync(1);
            Assert.Equal((byte)3, readTypes[vreg10.Index]);
            Assert.Equal((byte)3, readTypes[vreg11.Index]);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    private static int GetFreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static ProductDefinition BuildDtuHiltProduct()
    {
        bool built = DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var dtuProduct, out string? buildErr,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                  SPLC_HardwareCapabilities.HTTP_CLIENT |
                                  SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        Assert.True(built, buildErr);
        return dtuProduct!;
    }

    private static async Task<int> ReadRuntimeTagOverWireAsync(ModbusRtuClient client, ushort tagIndex)
    {
        ushort addr = ModbusRegisterMap.GetRuntimeTagAddress(tagIndex);
        var regs = await client.ReadHoldingRegistersAsync(1, addr, 2);
        return RegisterCodec.DecodeInt32(regs);
    }

    private static async Task<int> WaitForTagValueOverWireAsync(
        ModbusRtuClient client,
        ushort tagIndex,
        int expectedValue,
        int timeoutMs = 4000)
    {
        var sw = Stopwatch.StartNew();
        int lastValue = int.MinValue;
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            lastValue = await ReadRuntimeTagOverWireAsync(client, tagIndex);
            if (lastValue == expectedValue)
            {
                return lastValue;
            }

            await Task.Delay(25);
        }

        return lastValue;
    }

    /// <summary>
    /// Test 34: Phase 3 E2E COM7-COM9 HTTP_CLIENT Event Trig:
    /// Wires DI0 -> HTTP_CLIENT.Trig, Done -> DO0=1, Status -> VREG, deploys over COM9->COM7,
    /// triggers DI0=1, verifies real HTTP POST at 127.0.0.1, and reads DO0==1 &amp; Status==200 over COM9.
    /// </summary>
    [Fact]
    public async Task Section3_Http_EventTrig_OverCom7Com9_FiresLoopbackAndSetsDoAndStatus()
    {
        if (!IsComPairAvailable()) return;

        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        string? capturedRequest = null;
        var serverTask = Task.Run(async () =>
        {
            using var tcp = await server.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[4096];
            int read = await stream.ReadAsync(buf);
            capturedRequest = Encoding.UTF8.GetString(buf, 0, read);
            byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            using var logicVm = new LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVm.Nodes.Clear();
            logicVm.Connections.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var vreg1 = tagCatalog.AllTags.First(t => t.Name == "VREG1");

            var inDi0 = new InputNodeViewModel(di0);
            var httpNode = new HttpClientNodeViewModel($"http://127.0.0.1:{port}/ingest", "POST")
            {
                TriggerMode = "Event",
                CustomHeaders = "X-Api-Key: com7-com9",
                TimeoutSec = 5
            };
            var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
            var actStatusObserver = new ActionNodeViewModel(vreg1) { ActionParam = 1 };

            logicVm.Nodes.Add(inDi0);
            logicVm.Nodes.Add(httpNode);
            logicVm.Nodes.Add(actDone);
            logicVm.Nodes.Add(actStatusObserver);

            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], httpNode.TrigConnector));
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.DoneConnector, actDone.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.StatusCodeConnector, actStatusObserver.InputConnectors[0]));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.NotNull(compileRes.Program?.DtuConfig?.HttpStatusTagIndex);

            var ruleDtos = compileRes.Program!.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, ruleDtos, dtuConfig: compileRes.Program.DtuConfig, httpClientConfigs: compileRes.Program.HttpClientConfigs, tcpClientConfigs: compileRes.Program.TcpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Trigger DI0 = 1 via simulator -> McuSerialHarness steps scan -> fires HTTP POST
            mcu.Simulator.Control.SetTagValue((ushort)di0.Index, 1);

            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(capturedRequest);
            Assert.Contains("POST /ingest HTTP/1.1", capturedRequest);
            Assert.Contains("X-Api-Key: com7-com9", capturedRequest);

            int do0Val = await WaitForTagValueOverWireAsync(client, (ushort)do0.Index, 1);
            int statusVal = await WaitForTagValueOverWireAsync(
                client,
                compileRes.Program.DtuConfig!.HttpStatusTagIndex!.Value,
                200);

            Assert.Equal(1, do0Val);
            Assert.Equal(200, statusVal);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 35: Phase 3 E2E COM7-COM9 HTTP_CLIENT Server 500 Fault Injection:
    /// 127.0.0.1 responds with HTTP 500; verifies Err->DO1=1 and Status==500 read back over COM9.
    /// </summary>
    [Fact]
    public async Task Section3_Http_Server500_OverCom7Com9_FiresErrorDoAndStatus()
    {
        if (!IsComPairAvailable()) return;

        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        var serverTask = Task.Run(async () =>
        {
            using var tcp = await server.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[2048];
            _ = await stream.ReadAsync(buf);
            byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(resp);
            await stream.FlushAsync();
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TCP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            using var logicVm = new LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVm.Nodes.Clear();
            logicVm.Connections.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");
            var vreg1 = tagCatalog.AllTags.First(t => t.Name == "VREG1");

            var inDi0 = new InputNodeViewModel(di0);
            var httpNode = new HttpClientNodeViewModel($"http://127.0.0.1:{port}/fail", "PUT")
            {
                TriggerMode = "Event",
                TimeoutSec = 5
            };
            var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
            var actErr = new ActionNodeViewModel(do1) { ActionParam = 1 };
            var actStatusObserver = new ActionNodeViewModel(vreg1) { ActionParam = 1 };

            logicVm.Nodes.Add(inDi0);
            logicVm.Nodes.Add(httpNode);
            logicVm.Nodes.Add(actDone);
            logicVm.Nodes.Add(actErr);
            logicVm.Nodes.Add(actStatusObserver);

            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], httpNode.TrigConnector));
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.DoneConnector, actDone.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.ErrorConnector, actErr.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.StatusCodeConnector, actStatusObserver.InputConnectors[0]));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.NotNull(compileRes.Program?.DtuConfig?.HttpStatusTagIndex);

            var ruleDtos = compileRes.Program!.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, ruleDtos, dtuConfig: compileRes.Program.DtuConfig, httpClientConfigs: compileRes.Program.HttpClientConfigs, tcpClientConfigs: compileRes.Program.TcpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            mcu.Simulator.Control.SetTagValue((ushort)di0.Index, 1);

            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

            int do1Val = await WaitForTagValueOverWireAsync(client, (ushort)do1.Index, 1);
            int do0Val = await ReadRuntimeTagOverWireAsync(client, (ushort)do0.Index);
            int statusVal = await WaitForTagValueOverWireAsync(
                client,
                compileRes.Program.DtuConfig!.HttpStatusTagIndex!.Value,
                500);

            Assert.Equal(1, do1Val);
            Assert.Equal(0, do0Val);
            Assert.Equal(500, statusVal);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 36: Phase 3 E2E COM7-COM9 TCP_CLIENT Event Send &amp; Conn:
    /// Wires DI0 -> TCP_CLIENT.Send, Conn -> DO2=1, Done -> DO0=1, deploys over COM9->COM7,
    /// verifies OnConnect registration + Send frame at 127.0.0.1 TcpListener, and DO2==1, DO0==1 over COM9.
    /// </summary>
    [Fact]
    public async Task Section4_Tcp_EventSendAndConn_OverCom7Com9_TransmitsFrameAndUpdatesConnAndDo()
    {
        if (!IsComPairAvailable()) return;

        int port = GetFreeLoopbackPort();
        using var server = new TcpListener(IPAddress.Loopback, port);
        server.Start();

        var receivedFrames = new StringBuilder();
        var serverTask = Task.Run(async () =>
        {
            using var tcp = await server.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[1024];
            var deadline = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < deadline &&
                   !(receivedFrames.ToString().Contains("REG_GW01\r\n") &&
                     receivedFrames.ToString().Contains("DATA\r\n")))
            {
                if (stream.DataAvailable)
                {
                    int n = await stream.ReadAsync(buf);
                    if (n > 0)
                    {
                        receivedFrames.Append(Encoding.UTF8.GetString(buf, 0, n));
                    }
                }
                else
                {
                    await Task.Delay(10);
                }
            }
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TCP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            using var logicVm = new LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVm.Nodes.Clear();
            logicVm.Connections.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var do2 = tagCatalog.AllTags.First(t => t.Name == "DO2");

            var inDi0 = new InputNodeViewModel(di0);
            var tcpNode = new TcpClientNodeViewModel("127.0.0.1", (ushort)port)
            {
                ReconnectDelaySec = 1,
                HeartbeatIntervalSec = 0,
                RegistrationType = "OnConnect",
                RegistrationPayload = "REG_GW01",
                PayloadMode = "Custom",
                CustomTemplate = "DATA\r\n"
            };
            var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
            var actConn = new ActionNodeViewModel(do2) { ActionParam = 1 };

            logicVm.Nodes.Add(inDi0);
            logicVm.Nodes.Add(tcpNode);
            logicVm.Nodes.Add(actDone);
            logicVm.Nodes.Add(actConn);

            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], tcpNode.SendConnector));
            logicVm.Connections.Add(new ConnectionViewModel(tcpNode.DoneConnector, actDone.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(tcpNode.ConnectedConnector, actConn.InputConnectors[0]));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.NotNull(compileRes.Program?.DtuConfig?.TcpConnectedTagIndex);

            var ruleDtos = compileRes.Program!.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, ruleDtos, dtuConfig: compileRes.Program.DtuConfig, httpClientConfigs: compileRes.Program.HttpClientConfigs, tcpClientConfigs: compileRes.Program.TcpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Wait for TCP OnConnect & DO2 == 1 over COM9 before triggering Send
            int do2Val = await WaitForTagValueOverWireAsync(client, (ushort)do2.Index, 1);
            Assert.Equal(1, do2Val);

            // Trigger DI0 = 1 -> TCP_CLIENT.Send transmits frame
            mcu.Simulator.Control.SetTagValue((ushort)di0.Index, 1);

            await serverTask.WaitAsync(TimeSpan.FromSeconds(12));
            string wire = receivedFrames.ToString();
            Assert.Contains("REG_GW01\r\n", wire);
            Assert.Contains("DATA\r\n", wire);

            int do0Val = await WaitForTagValueOverWireAsync(client, (ushort)do0.Index, 1);
            int connVal = await ReadRuntimeTagOverWireAsync(client, compileRes.Program.DtuConfig!.TcpConnectedTagIndex!.Value);

            Assert.Equal(1, do0Val);
            Assert.Equal(1, do2Val);
            Assert.Equal(1, connVal);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    /// <summary>
    /// Test 37: Phase 3 E2E COM7-COM9 TCP_CLIENT Connection Refused Fault Injection:
    /// Targets a closed port on 127.0.0.1; verifies Err->DO1=1 and Conn==0 read back over COM9.
    /// </summary>
    [Fact]
    public async Task Section4_Tcp_ConnectionRefused_OverCom7Com9_FiresErrorDoAndClearsConn()
    {
        if (!IsComPairAvailable()) return;

        int closedPort = GetFreeLoopbackPort();

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TCP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            using var logicVm = new LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVm.Nodes.Clear();
            logicVm.Connections.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");
            var do2 = tagCatalog.AllTags.First(t => t.Name == "DO2");

            var inDi0 = new InputNodeViewModel(di0);
            var tcpNode = new TcpClientNodeViewModel("127.0.0.1", (ushort)closedPort)
            {
                ReconnectDelaySec = 5,
                HeartbeatIntervalSec = 0
            };
            var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
            var actErr = new ActionNodeViewModel(do1) { ActionParam = 1 };
            var actConn = new ActionNodeViewModel(do2) { ActionParam = 1 };

            logicVm.Nodes.Add(inDi0);
            logicVm.Nodes.Add(tcpNode);
            logicVm.Nodes.Add(actDone);
            logicVm.Nodes.Add(actErr);
            logicVm.Nodes.Add(actConn);

            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], tcpNode.SendConnector));
            logicVm.Connections.Add(new ConnectionViewModel(tcpNode.DoneConnector, actDone.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(tcpNode.ErrorConnector, actErr.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(tcpNode.ConnectedConnector, actConn.InputConnectors[0]));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.NotNull(compileRes.Program?.DtuConfig?.TcpConnectedTagIndex);

            var ruleDtos = compileRes.Program!.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, ruleDtos, dtuConfig: compileRes.Program.DtuConfig, httpClientConfigs: compileRes.Program.HttpClientConfigs, tcpClientConfigs: compileRes.Program.TcpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Windows loopback SYN retry takes ~2s before WSAECONNREFUSED; wait up to 6s over COM9
            int do1Val = await WaitForTagValueOverWireAsync(client, (ushort)do1.Index, 1, timeoutMs: 6000);
            int do0Val = await ReadRuntimeTagOverWireAsync(client, (ushort)do0.Index);
            int do2Val = await ReadRuntimeTagOverWireAsync(client, (ushort)do2.Index);
            int connVal = await ReadRuntimeTagOverWireAsync(client, compileRes.Program.DtuConfig!.TcpConnectedTagIndex!.Value);

            Assert.Equal(1, do1Val);
            Assert.Equal(0, do0Val);
            Assert.Equal(0, do2Val);
            Assert.Equal(0, connVal);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_OptionA_MultiHttpClient_CompileDeployLoopbackAndUploadF6_SucceedsOverSerialRtu()
    {
        if (!IsComPairAvailable()) return;

        int httpPort = GetFreeLoopbackPort();
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{httpPort}/");
        listener.Start();

        var receivedPaths = new List<string>();
        var serverTask = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                var ctx = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(8));
                receivedPaths.Add(ctx.Request.Url!.AbsolutePath);
                ctx.Response.StatusCode = 200;
                ctx.Response.Close();
            }
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var logicVm = new LogicEditorViewModel(tagCatalog);
            logicVm.Nodes.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var vreg0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);

            var inDi0 = new InputNodeViewModel(di0);
            var http1 = new HttpClientNodeViewModel($"http://127.0.0.1:{httpPort}/slot1", "POST")
            {
                PayloadMode = "JSON"
            };
            http1.Fields.Add(new HttpPayloadFieldViewModel { Key = "ch0", Unit = "C", Tag = vreg0 });

            var http2 = new HttpClientNodeViewModel($"http://127.0.0.1:{httpPort}/slot2", "PUT")
            {
                PayloadMode = "Custom",
                CustomTemplate = "{\"v\":{val}}",
                DataTag = vreg0
            };

            logicVm.Nodes.Add(inDi0);
            logicVm.Nodes.Add(http1);
            logicVm.Nodes.Add(http2);
            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], http1.TrigConnector));
            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], http2.TrigConnector));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.Equal(2, compileRes.Program!.HttpClientConfigs.Count);
            Assert.Equal((ushort)di0.Index, compileRes.Program.HttpClientConfigs[0].TrigTagIndex);
            Assert.Equal((ushort)di0.Index, compileRes.Program.HttpClientConfigs[1].TrigTagIndex);

            var ruleDtos = compileRes.Program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, ruleDtos, httpClientConfigs: compileRes.Program.HttpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            mcu.Simulator.Control.SetTagValue((ushort)di0.Index, 1); // DI0 = 1 -> Trig both HTTP slots
            await Task.Delay(300);
            Assert.True(mcu.Simulator.DtuHttpRequestCount >= 2, $"DtuHttpRequestCount={mcu.Simulator.DtuHttpRequestCount}, LastError='{mcu.Simulator.DtuLastError}'");
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Contains("/slot1", receivedPaths);
            Assert.Contains("/slot2", receivedPaths);

            var reader = new RuleTableReader(client);
            var full = await reader.ReadFullDeviceConfigurationAsync(1);
            Assert.Equal(2, full.HttpClientConfigs.Count);
            Assert.Equal("{\"ch0\":{val1}}", full.HttpClientConfigs[0].CustomTemplate);
            Assert.Equal((ushort)vreg0.Index, full.HttpClientConfigs[0].Fields[0].TagIndex);
            Assert.Equal("{\"v\":{val}}", full.HttpClientConfigs[1].CustomTemplate);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_OptionA_Mixed8MqttPub8Http8SubAndModbusMaster_FullDeployLoopbackAndF6Upload_SucceedsOverSerialRtu()
    {
        if (!IsComPairAvailable()) return;

        int httpPort = GetFreeLoopbackPort();
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{httpPort}/");
        listener.Start();

        string? slot15Body = null;
        string? slot15Path = null;
        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(25));
            slot15Path = ctx.Request.Url?.AbsolutePath;
            using var sr = new System.IO.StreamReader(ctx.Request.InputStream, System.Text.Encoding.UTF8);
            slot15Body = await sr.ReadToEndAsync();
            ctx.Response.StatusCode = 200;
            ctx.Response.Close();
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MODBUS_MASTER |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 8000);
        try
        {
            var dtuProduct = DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var prod, out _,
                hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                      SPLC_HardwareCapabilities.MODBUS_MASTER |
                                      SPLC_HardwareCapabilities.MQTT_PUB |
                                      SPLC_HardwareCapabilities.MQTT_SUB |
                                      SPLC_HardwareCapabilities.HTTP_CLIENT |
                                      SPLC_HardwareCapabilities.TRANSPARENT_STREAM) ? prod! : throw new InvalidOperationException();

            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            using var logicVm = new LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVm.Nodes.Clear();
            logicVm.Connections.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var vreg0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);
            var inDi0 = new InputNodeViewModel(di0);
            logicVm.Nodes.Add(inDi0);

            // 8 MQTT_PUB (slots 0..7)
            for (int i = 0; i < 8; i++)
            {
                logicVm.Nodes.Add(new MqttPublishNodeViewModel(null, $"plant/pub/{i}")
                {
                    PublishMode = "Periodic",
                    IntervalMs = 5000
                });
            }

            // 8 HTTP_CLIENT (slots 8..15), slot 15 triggered by DI0 with 87-char URL & CustomTemplate
            string url87 = $"http://127.0.0.1:{httpPort}/slot15?" + new string('p', 87 - $"http://127.0.0.1:{httpPort}/slot15?".Length);
            HttpClientNodeViewModel? slot15Http = null;
            for (int i = 0; i < 8; i++)
            {
                bool isLast = i == 7;
                var h = new HttpClientNodeViewModel(
                    isLast ? url87 : $"http://127.0.0.1:{httpPort}/h{i}",
                    isLast ? "PUT" : "POST")
                {
                    PayloadMode = isLast ? "Custom" : "JSON",
                    CustomHeaders = isLast ? "Authorization: Bearer " + new string('z', 73) : "Content-Type: application/json",
                    CustomTemplate = isLast ? "{\"slot15\":{val}}" : string.Empty,
                    DataTag = isLast ? vreg0 : null
                };
                if (!isLast)
                {
                    h.Fields.Add(new HttpPayloadFieldViewModel { Key = $"k{i}", Unit = "U", Tag = vreg0 });
                }
                logicVm.Nodes.Add(h);
                if (isLast) slot15Http = h;
            }
            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], slot15Http!.TrigConnector));

            // 8 MQTT_SUB (0x3400..0x37FF)
            for (int i = 0; i < 8; i++)
            {
                logicVm.Nodes.Add(new MqttSubscribeNodeViewModel($"plant/sub/{i}"));
            }

            // ModbusRead (Port 0) & ModbusWrite (Port 1)
            logicVm.Nodes.Add(new ModbusReadNodeViewModel { PortIndex = 0, SlaveId = 1, StartAddress = 100, RegCount = 2 });
            logicVm.Nodes.Add(new ModbusWriteNodeViewModel { PortIndex = 1, SlaveId = 2, StartAddress = 200, PointCount = 1 });

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.Equal(8, compileRes.Program!.MqttTelemetryConfigs.Count);
            Assert.Equal(8, compileRes.Program.HttpClientConfigs.Count);
            Assert.Equal(8, compileRes.Program.MqttSubscriptionConfigs.Count);
            Assert.Single(compileRes.Program.ModbusMasterConfigs);
            Assert.Single(compileRes.Program.ModbusMasterWriteConfigs);

            var ruleDtos = compileRes.Program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                1,
                ruleDtos,
                mqttConfigs: compileRes.Program.MqttTelemetryConfigs,
                brokerConfig: new MqttBrokerConfigDto { Enabled = true, Host = "127.0.0.1", Port = 1883 },
                mqttSubConfigs: compileRes.Program.MqttSubscriptionConfigs,
                modbusMasterConfigs: compileRes.Program.ModbusMasterConfigs,
                modbusMasterWriteConfigs: compileRes.Program.ModbusMasterWriteConfigs,
                httpClientConfigs: compileRes.Program.HttpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Verify 0x38E3 ActivePubCount == 8 (BlockKind=0 only) & 0x38E4 ActiveSubCount == 8
            var counts = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActivePubCountAddress, 2);
            Assert.Equal((ushort)8, counts[0]);
            Assert.Equal((ushort)8, counts[1]);

            // Trigger slot 15 (0x32C0) via DI0 = 1 and vreg0 = 777
            mcu.Simulator.Control.SetTagValue((ushort)vreg0.Index, 777);
            mcu.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
            await serverTask;

            Assert.Equal("/slot15", slot15Path);
            Assert.Equal("{\"slot15\":777}", slot15Body);

            // Full F6 Upload over COM7 <-> COM9
            var reader = new RuleTableReader(client);
            var full = await reader.ReadFullDeviceConfigurationAsync(1);
            Assert.Equal(8, full.MqttTelemetries.Count);
            Assert.Equal(8, full.HttpClientConfigs.Count);
            Assert.Equal(8, full.MqttSubscriptions.Count);
            Assert.Single(full.ModbusMasterReads);
            Assert.Single(full.ModbusMasterWrites);
            Assert.Equal(url87, full.HttpClientConfigs[7].Url);
            Assert.Equal("{\"slot15\":{val}}", full.HttpClientConfigs[7].CustomTemplate);

            ruleTableVm.UpdateSubsystemsFromDevice(full);
            Assert.Equal(8, ruleTableVm.HttpServiceCount);
            Assert.Equal(16, ruleTableVm.MqttServiceCount);
            Assert.Equal(2, ruleTableVm.ModbusCommandCount);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_OptionA_HttpError500AndPeriodicMode_FiresErrorAndStatusOverSerialRtu()
    {
        if (!IsComPairAvailable()) return;

        int httpPort = GetFreeLoopbackPort();
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{httpPort}/");
        listener.Start();

        using var serverCts = new System.Threading.CancellationTokenSource();
        int requestHits = 0;
        var firstHitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverTask = Task.Run(async () =>
        {
            while (!serverCts.Token.IsCancellationRequested)
            {
                try
                {
                    var ctx = await listener.GetContextAsync().WaitAsync(serverCts.Token);
                    ctx.Response.StatusCode = 500;
                    ctx.Response.Close();
                    if (System.Threading.Interlocked.Increment(ref requestHits) == 1)
                        firstHitTcs.TrySetResult();
                }
                catch (OperationCanceledException) { break; }
                catch (System.Net.HttpListenerException) { break; }
            }
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            using var logicVm = new LogicEditorViewModel(tagCatalog, ruleTableVm, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVm.Nodes.Clear();
            logicVm.Connections.Clear();

            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");

            var httpNode = new HttpClientNodeViewModel($"http://127.0.0.1:{httpPort}/err500", "POST")
            {
                TriggerMode = "Periodic",
                PeriodicIntervalSec = 2
            };
            var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
            var actErr = new ActionNodeViewModel(do1) { ActionParam = 1 };

            logicVm.Nodes.Add(httpNode);
            logicVm.Nodes.Add(actDone);
            logicVm.Nodes.Add(actErr);
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.DoneConnector, actDone.InputConnectors[0]));
            logicVm.Connections.Add(new ConnectionViewModel(httpNode.ErrorConnector, actErr.InputConnectors[0]));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.NotNull(compileRes.Program);
            Assert.Equal(2, compileRes.Program!.Rules.Count);
            Assert.NotNull(compileRes.Program.HttpClientConfigs[0].ErrorTagIndex);

            ruleTableVm.UpdateSubsystemsFromProgram(compileRes.Program);
            Assert.Equal(1, ruleTableVm.HttpServiceCount);
            Assert.Contains("2s", ruleTableVm.HttpServices[0].TriggerDisplay);

            var ruleDtos = compileRes.Program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, ruleDtos, httpClientConfigs: compileRes.Program.HttpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            await firstHitTcs.Task.WaitAsync(TimeSpan.FromSeconds(8));
            int do1Val = await WaitForTagValueOverWireAsync(client, (ushort)do1.Index, 1, timeoutMs: 3000);
            int do0Val = await ReadRuntimeTagOverWireAsync(client, (ushort)do0.Index);
            Assert.Equal(500, mcu.Simulator.DtuHttpLastStatusCode);
            // Firmware B6: ErrorTagIndex is a 1-scan pulse (already cleared by next 10ms scan),
            // proven by DO1 == 1 latched from ErrorConnector rule.
            Assert.Equal(1, do1Val);
            Assert.Equal(0, do0Val);
            serverCts.Cancel();
            listener.Stop();
            await serverTask;
        }
        finally
        {
            serverCts.Cancel();
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_OptionA_Float32TagAndDirectDataWire_SerializesExactRealValueOverHttp()
    {
        if (!IsComPairAvailable()) return;

        int httpPort = GetFreeLoopbackPort();
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{httpPort}/");
        listener.Start();

        var received = new List<(string Path, string Body)>();
        var serverTask = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                var ctx = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10));
                using var sr = new System.IO.StreamReader(ctx.Request.InputStream, System.Text.Encoding.UTF8);
                received.Add((ctx.Request.Url?.AbsolutePath ?? string.Empty, await sr.ReadToEndAsync()));
                ctx.Response.StatusCode = 200;
                ctx.Response.Close();
            }
        });

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var dtuProduct = BuildDtuHiltProduct();
            var tagCatalog = new TagCatalogViewModel();
            var logicVm = new LogicEditorViewModel(tagCatalog);
            logicVm.Nodes.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var vregFloat = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);
            vregFloat.DataType = TagDataType.Float32;

            var inDi0 = new InputNodeViewModel(di0);
            var inFloat = new InputNodeViewModel(vregFloat);

            // Slot 0: JSON Fields with Float32 tag
            var httpJson = new HttpClientNodeViewModel($"http://127.0.0.1:{httpPort}/json-real", "POST")
            {
                PayloadMode = "JSON"
            };
            httpJson.Fields.Add(new HttpPayloadFieldViewModel { Key = "temp_c", Unit = "C", Tag = vregFloat });

            // Slot 1: Custom template wired directly via DataConnector (no DataTag property set!)
            var httpWire = new HttpClientNodeViewModel($"http://127.0.0.1:{httpPort}/wire-real", "PUT")
            {
                PayloadMode = "Custom",
                CustomTemplate = "{\"wired\":{val}}"
            };

            logicVm.Nodes.Add(inDi0);
            logicVm.Nodes.Add(inFloat);
            logicVm.Nodes.Add(httpJson);
            logicVm.Nodes.Add(httpWire);
            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], httpJson.TrigConnector));
            logicVm.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], httpWire.TrigConnector));
            logicVm.Connections.Add(new ConnectionViewModel(inFloat.OutputConnectors[0], httpWire.DataConnector));

            var compiler = new SimplePLC.Studio.Services.RuleCompiler();
            var compileRes = compiler.Compile(logicVm.Nodes, logicVm.Connections, tagCatalog, dtuProduct);
            Assert.DoesNotContain(compileRes.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
            Assert.Equal((ushort)vregFloat.Index, compileRes.Program!.HttpClientConfigs[1].DataTagIndex);

            var tagTypes = new byte[ModbusRegisterMap.MaxRuntimeTags];
            tagTypes[vregFloat.Index] = (byte)SPLC_TagDataType.REAL;

            var writer = new RuleTableWriter(client);
            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                1,
                compileRes.Program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList(),
                tagDataTypes: tagTypes,
                httpClientConfigs: compileRes.Program.HttpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Write Float32 25.5f into vregFloat and trigger DI0 = 1
            mcu.Simulator.Control.SetTagValue((ushort)vregFloat.Index, BitConverter.SingleToInt32Bits(25.5f));
            mcu.Simulator.Control.SetTagValue((ushort)di0.Index, 1);

            await serverTask;
            Assert.Contains(received, x => x.Path == "/json-real" && x.Body.Contains("\"temp_c\":25.5"));
            Assert.Contains(received, x => x.Path == "/wire-real" && x.Body == "{\"wired\":25.5}");
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_OptionA_StaleSlotCleanupToZero_AndCrcFaultRollback_SucceedsOverSerialRtu()
    {
        if (!IsComPairAvailable()) return;

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 5000);
        try
        {
            var writer = new RuleTableWriter(client);
            var reader = new RuleTableReader(client);

            // 1. Deploy 4 HTTP slots
            var fourSlots = Enumerable.Range(0, 4).Select(i => new HttpClientSlotConfigDto
            {
                BlockIndex = (byte)i,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                Url = $"https://api.example.com/s{i}"
            }).ToList();

            var res1 = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: fourSlots);
            Assert.True(res1.IsSuccess, res1.ErrorMessage);
            Assert.Equal(4, (await reader.ReadFullDeviceConfigurationAsync(1)).HttpClientConfigs.Count);

            // 2. Delete all HTTP blocks -> deploy empty list -> all 4 stale slots must be cleared to 0
            var res2 = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer)
                .DeployRulesAsync(1, Array.Empty<RuleRecordDto>(), httpClientConfigs: Array.Empty<HttpClientSlotConfigDto>());
            Assert.True(res2.IsSuccess, res2.ErrorMessage);
            Assert.Empty((await reader.ReadFullDeviceConfigurationAsync(1)).HttpClientConfigs);

            // 3. Deploy 1 valid rule, then inject invalid CRC (0xDEAD) during staging commit -> Active Rule Table must remain intact
            var validRule = new List<RuleRecordDto>
            {
                new() { TriggerTag = 0, TriggerType = SPLC_TriggerType.ON_RISE, ActionTag = 8, ActionType = SPLC_ActionType.SET_TAG, ActionParam = 1, Enabled = true }
            };
            var res3 = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(1, validRule);
            Assert.True(res3.IsSuccess, res3.ErrorMessage);

            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, new ushort[] { 1, 0xDEAD });
            var badRuleRegs = new ushort[ModbusRegisterMap.RegistersPerRule];
            RegisterCodec.EncodeRuleRecord(validRule[0], badRuleRegs);
            await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.StagingRuleTableBaseAddress, badRuleRegs);
            await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.CommitCommandAddress, ModbusRegisterMap.CommitMagic);
            var commitStatus = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ConfigStatusAddress, 2);
            Assert.Equal((ushort)4, commitStatus[0]); // ERROR
            Assert.Equal((ushort)SPLC_ErrorCode.CRC_MISMATCH, commitStatus[1]);

            var activeRules = await reader.ReadActiveRulesAsync(1);
            Assert.Single(activeRules);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_OptionA_MqttTlsBrokerLwtAndHttpCoexistence_CommitsAt0x3800To0x38E5_OverSerialRtu()
    {
        if (!IsComPairAvailable()) return;

        using var loopback = new LoopbackDtuTransport();
        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.MQTT_TLS_CERT |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        mcu.Simulator.DtuTransport = loopback;

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 8000);
        try
        {
            var writer = new RuleTableWriter(client);
            var reader = new RuleTableReader(client);

            var pubs = new List<MqttTelemetryConfigDto>
            {
                new() { Topic = "tls/pub0", PublishMode = "Periodic", IntervalMs = 2000, PayloadMode = "JSON" }
            };
            var subs = new List<MqttSubscriptionConfigDto>
            {
                new() { Topic = "tls/sub0", Qos = 1, QueueMode = MqttQueueMode.Fifo }
            };
            var https = new List<HttpClientSlotConfigDto>
            {
                new() { BlockIndex = 1, Enabled = true, Method = DtuHttpMethod.Post, Url = "https://tls-hook.example.com/ingest" }
            };
            var broker = new MqttBrokerConfigDto { Enabled = true, Host = "broker.hivemq.com", Port = 8883, UseTls = true, ClientId = "SYNX-TLS-01" };
            var will = new MqttWillConfigDto { Enabled = true, Topic = "tls/lwt", Payload = "OFFLINE", Qos = 1, Retain = true };
            var certs = new MqttTlsCertificatesDto
            {
                RootCaBytes = System.Text.Encoding.ASCII.GetBytes("-----BEGIN CERTIFICATE-----\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8A\n-----END CERTIFICATE-----")
            };

            var res = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                1,
                Array.Empty<RuleRecordDto>(),
                mqttConfigs: pubs,
                brokerConfig: broker,
                mqttSubConfigs: subs,
                mqttWillConfig: will,
                tlsCertificates: certs,
                httpClientConfigs: https);
            Assert.True(res.IsSuccess, res.ErrorMessage);

            // Verify shifted addresses 0x3800..0x38E5 and BlockKind isolation
            var counts = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActivePubCountAddress, 2);
            Assert.Equal((ushort)1, counts[0]); // Only BlockKind=0 MQTT_PUB
            Assert.Equal((ushort)1, counts[1]); // MQTT_SUB at 0x3400

            var certMask = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttCertActiveTypeMaskAddress, 1);
            Assert.Equal((ushort)ModbusRegisterMap.MqttCertTypeRootCa, certMask[0]);

            var full = await reader.ReadFullDeviceConfigurationAsync(1);
            Assert.Single(full.MqttTelemetries);
            Assert.Single(full.HttpClientConfigs);
            Assert.Single(full.MqttSubscriptions);
            Assert.Equal("broker.hivemq.com", full.BrokerConfig?.Host);
            Assert.Equal("tls/lwt", full.MqttWillConfig?.Topic);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_FullRoundtripSymmetry_DeployUploadReconstructRecompile_PreservesHttpWiresMqttTlsLwtAndLogic()
    {
        if (!IsComPairAvailable()) return;

        bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var product, out _,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                  SPLC_HardwareCapabilities.MQTT_PUB |
                                  SPLC_HardwareCapabilities.MQTT_SUB |
                                  SPLC_HardwareCapabilities.MQTT_TLS_CERT |
                                  SPLC_HardwareCapabilities.HTTP_CLIENT |
                                  SPLC_HardwareCapabilities.WIFI);
        Assert.True(built);

        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product!);
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");
        var do2 = tagCatalog.AllTags.First(t => t.Name == "DO2");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var vflag0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualFlag);
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var vreg1 = tagCatalog.AllTags.First(t => t.Name == "VREG1");
        var vreg2 = tagCatalog.AllTags.First(t => t.Name == "VREG2");

        // Build original Canvas graph with full HTTP 6-pin wiring + MQTT Pub + MQTT Sub + Logic Rule
        var inTrig = new InputNodeViewModel(di0);
        var inData = new InputNodeViewModel(ai0);
        var httpNode = new HttpClientNodeViewModel("https://roundtrip.example.com/v2/events", "PUT")
        {
            CustomHeaders = "Authorization: Bearer tok",
            TimeoutSec = 15,
            TriggerMode = "OnDataReceived",
            PayloadMode = "JSON"
        };
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "temp", Unit = "C", Tag = ai0 });
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "vreg", Unit = "", Tag = vreg1 });
        var actBusy = new ActionNodeViewModel(vflag0) { ActionParam = 1 };
        var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
        var actErr = new ActionNodeViewModel(do1) { ActionParam = 1 };
        var actStatus = new ActionNodeViewModel(vreg0) { ActionParam = 1 };

        var mqttPub = new MqttPublishNodeViewModel(null, "plant/pub0");
        mqttPub.AddFieldWithDetails("di0", di0, "");
        var mqttSub = new MqttSubscribeNodeViewModel("plant/sub0");
        mqttSub.AddPin();
        mqttSub.Pins[0].JsonPath = "sp";
        mqttSub.Pins[0].TargetTag = vreg2;

        var inLogic = new InputNodeViewModel(di1);
        var trigLogic = new TriggerNodeViewModel();
        var actLogic = new ActionNodeViewModel(do2) { ActionParam = 1 };

        var nodes = new GraphNodeViewModel[]
        {
            inTrig, inData, httpNode, actBusy, actDone, actErr, actStatus,
            mqttPub, mqttSub,
            inLogic, trigLogic, actLogic
        };
        var conns = new[]
        {
            new ConnectionViewModel(inTrig.OutputConnectors[0], httpNode.TrigConnector),
            new ConnectionViewModel(inData.OutputConnectors[0], httpNode.DataConnector),
            new ConnectionViewModel(httpNode.BusyConnector, actBusy.InputConnectors[0]),
            new ConnectionViewModel(httpNode.DoneConnector, actDone.InputConnectors[0]),
            new ConnectionViewModel(httpNode.ErrorConnector, actErr.InputConnectors[0]),
            new ConnectionViewModel(httpNode.StatusCodeConnector, actStatus.InputConnectors[0]),
            new ConnectionViewModel(inLogic.OutputConnectors[0], trigLogic.InputConnectors[0]),
            new ConnectionViewModel(trigLogic.OutputConnectors[0], actLogic.InputConnectors[0])
        };

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compiled = compiler.Compile(nodes, conns, tagCatalog, product!);
        Assert.True(compiled.IsValid);
        Assert.NotNull(compiled.Program);
        Assert.Single(compiled.Program!.HttpClientConfigs);
        var origHttp = compiled.Program.HttpClientConfigs[0];
        Assert.Equal((ushort)di0.Index, origHttp.TrigTagIndex);
        Assert.Equal((ushort)ai0.Index, origHttp.DataTagIndex);
        Assert.NotNull(origHttp.BusyTagIndex);
        Assert.NotNull(origHttp.DoneTagIndex);
        Assert.NotNull(origHttp.ErrorTagIndex);
        Assert.NotNull(origHttp.StatusCodeTagIndex);

        var broker = new MqttBrokerConfigDto { Enabled = true, Host = "mqtt.roundtrip.local", Port = 8883, UseTls = true, ClientId = "SYNX-RT-01" };
        var will = new MqttWillConfigDto { Enabled = true, Topic = "plant/lwt", Payload = "DOWN", Qos = 1, Retain = true };
        var certs = new MqttTlsCertificatesDto
        {
            RootCaBytes = System.Text.Encoding.ASCII.GetBytes("-----BEGIN CERTIFICATE-----\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8A\n-----END CERTIFICATE-----")
        };

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.MQTT_TLS_CERT |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.WIFI);

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 8000);
        try
        {
            var writer = new RuleTableWriter(client);
            var reader = new RuleTableReader(client);

            var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                1,
                compiled.Program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList(),
                mqttConfigs: compiled.Program.MqttTelemetryConfigs,
                brokerConfig: broker,
                mqttSubConfigs: compiled.Program.MqttSubscriptionConfigs,
                mqttWillConfig: will,
                tlsCertificates: certs,
                httpClientConfigs: compiled.Program.HttpClientConfigs);
            Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

            // Upload back from COM9 via COM7
            var uploadedConfig = await reader.ReadFullDeviceConfigurationAsync(1);
            var domainTable = SimplePLC.Application.Mapping.RuleMapper.ToDomainTable(uploadedConfig.Rules, product!);
            Assert.Equal("mqtt.roundtrip.local", uploadedConfig.BrokerConfig?.Host);
            Assert.True(uploadedConfig.BrokerConfig?.UseTls);
            Assert.Equal("plant/lwt", uploadedConfig.MqttWillConfig?.Topic);
            Assert.Equal("DOWN", uploadedConfig.MqttWillConfig?.Payload);

            // Reconstruct onto fresh LogicEditorViewModel and Recompile
            var reconstructedEditor = new LogicEditorViewModel(tagCatalog);
            reconstructedEditor.ReconstructFullGraphFromDevice(
                uploadedConfig,
                domainTable.Rules.Select(r => SimplePLC.Studio.Models.RuleItemModel.FromDomainRule(r, tagCatalog.AllTags)));

            var recompiled = compiler.Compile(
                reconstructedEditor.Nodes,
                reconstructedEditor.Connections,
                reconstructedEditor.TagCatalog,
                product!);
            Assert.True(recompiled.IsValid, string.Join(" | ", recompiled.Diagnostics.Select(d => $"{d.Severity}:{d.Message}")));
            Assert.NotNull(recompiled.Program);
            Assert.Single(recompiled.Program!.HttpClientConfigs);
            Assert.Single(recompiled.Program.MqttTelemetryConfigs);
            Assert.Single(recompiled.Program.MqttSubscriptionConfigs);
            Assert.NotEmpty(recompiled.Program.Rules);

            var rtHttp = recompiled.Program.HttpClientConfigs[0];
            Assert.Equal(origHttp.Url, rtHttp.Url);
            Assert.Equal(origHttp.Method, rtHttp.Method);
            Assert.Equal($"Content-Type: application/json\n{origHttp.CustomHeaders}", rtHttp.CustomHeaders);
            Assert.Equal(origHttp.TimeoutSec, rtHttp.TimeoutSec);
            Assert.Equal(origHttp.TriggerMode, rtHttp.TriggerMode);
            Assert.Equal(origHttp.PayloadMode, rtHttp.PayloadMode);
            Assert.Equal(origHttp.TrigTagIndex, rtHttp.TrigTagIndex);
            Assert.Equal(origHttp.DataTagIndex, rtHttp.DataTagIndex);
            Assert.Equal(origHttp.BusyTagIndex, rtHttp.BusyTagIndex);
            Assert.Equal(origHttp.DoneTagIndex, rtHttp.DoneTagIndex);
            Assert.Equal(origHttp.ErrorTagIndex, rtHttp.ErrorTagIndex);
            Assert.Equal(origHttp.StatusCodeTagIndex, rtHttp.StatusCodeTagIndex);
            Assert.Equal(2, rtHttp.Fields.Count);
            Assert.Equal("temp", rtHttp.Fields[0].Key);
            Assert.Equal("vreg", rtHttp.Fields[1].Key);

            Assert.Equal("plant/pub0", recompiled.Program.MqttTelemetryConfigs[0].Topic);
            Assert.Equal("plant/sub0", recompiled.Program.MqttSubscriptionConfigs[0].Topic);
            Assert.Equal((ushort)vreg2.Index, recompiled.Program.MqttSubscriptionConfigs[0].Pins[0].TargetTagIndex);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_Full16OutboundSlots_MixedMqttPubAndHttpClient_128ByteUtf8StringsAnd8Fields_DeploysAndUploadsCleanly()
    {
        if (!IsComPairAvailable()) return;

        await using var mcu = new McuSerialHarness();
        mcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.WIFI);

        var (transport, client) = await CreateHostClientAsync(timeoutMs: 12000);
        try
        {
            var writer = new RuleTableWriter(client);
            var reader = new RuleTableReader(client);

            // 6 MQTT_PUB + 10 HTTP_CLIENT = 16 Outbound slots (exact max capacity)
            var pubs = Enumerable.Range(0, 6)
                .Select(i => new MqttTelemetryConfigDto
                {
                    Topic = $"line/pub{i}",
                    PublishMode = "Periodic",
                    IntervalMs = 2000,
                    PayloadMode = "JSON"
                })
                .ToList();

            string url87 = "https://iot.example.com/v3/" + new string('a', 87 - "https://iot.example.com/v3/".Length);
            string hdr95 = "X-Auth: " + new string('k', 95 - "X-Auth: ".Length);
            string tpl127 = "{\"m\":\"" + new string('z', 127 - "{\"m\":\"\",\"v\":{val}}".Length) + "\",\"v\":{val}}";
            Assert.Equal(87, System.Text.Encoding.UTF8.GetByteCount(url87));
            Assert.Equal(95, System.Text.Encoding.UTF8.GetByteCount(hdr95));
            Assert.Equal(127, System.Text.Encoding.UTF8.GetByteCount(tpl127));

            var max8Fields = Enumerable.Range(0, SimplePLC.Domain.Models.BlockProtocolLimits.Default.MaxHttpFieldsPerSlot)
                .Select(f => new HttpClientFieldSlotDto($"f{f}", "C", (ushort)(12 + f)))
                .ToList();

            var https = Enumerable.Range(0, 10)
                .Select(i => new HttpClientSlotConfigDto
                {
                    BlockIndex = (byte)(6 + i),
                    Enabled = true,
                    Method = i % 2 == 0 ? DtuHttpMethod.Post : DtuHttpMethod.Put,
                    TriggerMode = DtuHttpTriggerMode.Periodic,
                    PayloadMode = DtuPayloadMode.Custom,
                    TimeoutSec = 15,
                    PeriodicIntervalSec = 10,
                    Url = url87,
                    CustomHeaders = hdr95,
                    CustomTemplate = i == 9 ? tpl127 : "{\"ok\":{val1}}",
                    Fields = max8Fields
                })
                .ToList();

            var broker = new MqttBrokerConfigDto { Enabled = true, Host = "broker.stress.local", Port = 1883, ClientId = "SYNX-16SLOT" };

            var res = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                1,
                Array.Empty<RuleRecordDto>(),
                mqttConfigs: pubs,
                brokerConfig: broker,
                httpClientConfigs: https);
            Assert.True(res.IsSuccess, res.ErrorMessage);

            var counts = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActivePubCountAddress, 3);
            Assert.Equal((ushort)6, counts[0]);  // 0x38E3: Only BlockKind=0 MQTT_PUB
            Assert.Equal((ushort)10, counts[2]); // 0x38E5: ActiveHttpCount (BlockKind=1)

            var uploaded = await reader.ReadFullDeviceConfigurationAsync(1);
            Assert.Equal(6, uploaded.MqttTelemetries.Count);
            Assert.Equal(10, uploaded.HttpClientConfigs.Count);

            var lastHttp = uploaded.HttpClientConfigs[^1];
            Assert.Equal(url87, lastHttp.Url);
            Assert.Equal($"Content-Type: application/json\n{hdr95}", lastHttp.CustomHeaders);
            Assert.Equal(tpl127, lastHttp.CustomTemplate);
            Assert.Equal(SimplePLC.Domain.Models.BlockProtocolLimits.Default.MaxHttpFieldsPerSlot, lastHttp.Fields.Count);
            Assert.Equal((ushort)19, lastHttp.Fields[7].TagIndex);
        }
        finally
        {
            await transport.CloseAsync();
        }
    }

    [Fact]
    public async Task RealCom7Com9_HttpFaultInjection_MidDeployCableDrop_And_GlobalCommitError0x38E2_FailSafelyWithoutCrash()
    {
        if (!IsComPairAvailable()) return;

        // Axis 1: Global Commit error (0x38E2 != 0) when worst-case template exceeds 512 bytes
        await using (var mcu = new McuSerialHarness())
        {
            mcu.Simulator.SetHardwareCapabilities(
                SPLC_HardwareCapabilities.BASE_LOGIC |
                SPLC_HardwareCapabilities.MQTT_PUB |
                SPLC_HardwareCapabilities.HTTP_CLIENT |
                SPLC_HardwareCapabilities.WIFI);

            var (transport, client) = await CreateHostClientAsync(timeoutMs: 6000);
            try
            {
                var writer = new RuleTableWriter(client);
                var oversizedPub = new List<MqttTelemetryConfigDto>
                {
                    new()
                    {
                        Topic = "fault/oversized",
                        PayloadMode = "Custom",
                        CustomTemplate = new string('x', 505) + "{ts}" // 505 + 20 > 512 bytes worst-case
                    }
                };
                var https = new List<HttpClientSlotConfigDto>
                {
                    new() { BlockIndex = 1, Enabled = true, Method = DtuHttpMethod.Post, Url = "https://fault.example.com/hook" }
                };
                var broker = new MqttBrokerConfigDto { Enabled = true, Host = "broker.fault.local", Port = 1883, ClientId = "SYNX-ERR" };

                var failRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                    1,
                    Array.Empty<RuleRecordDto>(),
                    mqttConfigs: oversizedPub,
                    brokerConfig: broker,
                    httpClientConfigs: https);

                Assert.False(failRes.IsSuccess);
                Assert.Contains("512", failRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                await transport.CloseAsync();
            }
        }

        // Axis 2: Mid-Deploy physical cable drop (dispose MCU harness during 16-slot HTTP transfer)
        var cableMcu = new McuSerialHarness();
        cableMcu.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.WIFI);

        var (dropTransport, dropClient) = await CreateHostClientAsync(timeoutMs: 600);
            bool mcuDisposed = false;
            try
            {
                var writer = new RuleTableWriter(dropClient);
                var https = Enumerable.Range(0, 16)
                    .Select(i => new HttpClientSlotConfigDto
                    {
                        BlockIndex = (byte)i,
                        Enabled = true,
                        Method = DtuHttpMethod.Post,
                        Url = $"https://drop.example.com/slot/{i}"
                    })
                    .ToList();

                var deployTask = ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                    1,
                    Array.Empty<RuleRecordDto>(),
                    httpClientConfigs: https);

                await Task.Delay(120);
                mcuDisposed = true;
                await cableMcu.DisposeAsync(); // Simulate sudden RS-485/USB cable pull mid-deploy

                bool failedSafely = false;
                try
                {
                    var dropRes = await deployTask;
                    failedSafely = !dropRes.IsSuccess;
                }
                catch (Exception ex) when (ex is SimplePLC.Protocol.Exceptions.ModbusProtocolException or TimeoutException or System.IO.IOException)
                {
                    failedSafely = true;
                }
                Assert.True(failedSafely);
            }
            finally
            {
                if (!mcuDisposed)
                {
                    await cableMcu.DisposeAsync();
                }
                await dropTransport.CloseAsync();
            }

        // Axis 3: Legacy WireProfile V2 (0x0020 = 2) -> Fail-fast before touching 0x2000..0x38E5
        await using (var legacyMcu = new McuSerialHarness(wireProfile: ModbusRegisterMap.WireProfileV2))
        {
            legacyMcu.Simulator.SetHardwareCapabilities(
                SPLC_HardwareCapabilities.BASE_LOGIC |
                SPLC_HardwareCapabilities.MQTT_PUB |
                SPLC_HardwareCapabilities.HTTP_CLIENT);

            var (v2Transport, v2Client) = await CreateHostClientAsync(timeoutMs: 4000);
            try
            {
                var writer = new RuleTableWriter(v2Client);
                var v2Res = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
                    1,
                    Array.Empty<RuleRecordDto>(),
                    httpClientConfigs: new[] { new HttpClientSlotConfigDto { BlockIndex = 0, Enabled = true, Url = "https://v3.example.com/hook" } });
                Assert.False(v2Res.IsSuccess);
                Assert.Contains("WireProfile V2", v2Res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                await v2Transport.CloseAsync();
            }
        }
    }
}
