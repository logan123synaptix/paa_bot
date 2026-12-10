using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SimplePLC.Domain.Enums;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Infrastructure.Tests;

/// <summary>
/// Bộ kiểm thử chấp nhận kiến trúc phân vùng IIoT Cloud Zone 0x2000 (SPLC V2.1)
/// Kiểm chứng năng lực mở rộng đồng thời 8 Topics MQTT Publish và 8 Topics MQTT Subscribe
/// theo nguyên tắc IEC 61508-3 Triad Testing (Happy Path, Boundary, Fault Injection).
/// </summary>
public sealed class Mqtt8Pub8SubArchitectureAcceptanceTests
{
    [Fact]
    public void ArchitectureConstants_VerifyCleanHexAlignmentAndCapacity()
    {
        // 1. Verify 16 Outbound blocks at 0x2000..0x33FF (each 320 regs = 0x140, total 5120 regs)
        Assert.Equal(16, ModbusRegisterMap.MqttMaxBlocks);
        Assert.Equal(320, ModbusRegisterMap.MqttRegistersPerBlock);
        Assert.Equal(640, ModbusRegisterMap.MqttBytesPerBlock);
        Assert.Equal(0x2000, ModbusRegisterMap.MqttTelemetryTableBaseAddress);
        Assert.Equal(5120, ModbusRegisterMap.MqttTableTotalLength);

        // 2. Verify 8 Sub blocks at 0x3400..0x37FF (each 128 regs = 0x80, total 1024 regs = 0x400)
        Assert.Equal(8, ModbusRegisterMap.MqttSubscribeMaxBlocks);
        Assert.Equal(128, ModbusRegisterMap.MqttSubscribeRegistersPerBlock);
        Assert.Equal(256, ModbusRegisterMap.MqttSubscribeBytesPerBlock);
        Assert.Equal(0x3400, ModbusRegisterMap.MqttSubscribeTableBaseAddress);
        Assert.Equal(1024, ModbusRegisterMap.MqttSubscribeTableTotalLength);

        // 3. Verify Broker and Will at 0x3800 and 0x3860
        Assert.Equal(0x3800, ModbusRegisterMap.MqttBrokerConfigBaseAddress);
        Assert.Equal(96, ModbusRegisterMap.MqttBrokerConfigRegisters);
        Assert.Equal(0x3860, ModbusRegisterMap.MqttWillConfigBaseAddress);
        Assert.Equal(32, ModbusRegisterMap.MqttWillConfigRegisters);
        Assert.Equal(0x3880, ModbusRegisterMap.MqttCertStagingBaseAddress);
        Assert.Equal(0x38C2, ModbusRegisterMap.MqttCertCommitAddress);

        // 4. Verify Global Commit & Status at 0x38E0
        Assert.Equal(0x38E0, ModbusRegisterMap.MqttGlobalCommitBaseAddress);
        Assert.Equal(6, ModbusRegisterMap.MqttGlobalCommitRegisters);
        Assert.Equal(0x38E0, ModbusRegisterMap.MqttGlobalCommitCmdAddress);
        Assert.Equal(0x38E1, ModbusRegisterMap.MqttGlobalCommitStatusAddress);
        Assert.Equal(0x38E2, ModbusRegisterMap.MqttGlobalCommitErrorCodeAddress);
    }

    [Fact]
    public void Boundary_BlockAddressCalculations_MatchExpectedHexOffsets()
    {
        // Outbound blocks (0..15): each 320 (0x140) registers
        for (int i = 0; i < 16; i++)
        {
            ushort expectedAddr = (ushort)(0x2000 + i * 0x140);
            Assert.Equal(expectedAddr, ModbusRegisterMap.GetMqttBlockAddress(i));
        }

        // Sub blocks (0..7): each 128 (0x80) registers
        for (int i = 0; i < 8; i++)
        {
            ushort expectedAddr = (ushort)(0x3400 + i * 0x80);
            Assert.Equal(expectedAddr, ModbusRegisterMap.GetMqttSubscribeBlockAddress(i));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(16)]
    [InlineData(99)]
    public void FaultInjection_InvalidBlockIndex_ThrowsArgumentOutOfRangeException(int invalidIndex)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.GetMqttBlockAddress(invalidIndex));
        Assert.Throws<ArgumentOutOfRangeException>(() => ModbusRegisterMap.GetMqttSubscribeBlockAddress(invalidIndex >= 8 ? invalidIndex : 8));
    }

    [Fact]
    public async Task HappyPath_DeployAndReadBack_8PubAnd8SubBlocks_PassesWith100PercentFidelity()
    {
        // Arrange: Khởi tạo Simulator và RuleTableWriter/Reader
        var client = new FakeModbusClient();
        await client.ConnectAsync("COM1");
        var writer = new RuleTableWriter(client);
        var reader = new RuleTableReader(client);

        var pubConfigs = new List<MqttTelemetryConfigDto>();
        for (int i = 0; i < 8; i++)
        {
            pubConfigs.Add(new MqttTelemetryConfigDto
            {
                Topic = $"plant/line{i + 1}/telemetry",
                PublishMode = (i % 2 == 0) ? "Periodic" : "COV",
                IntervalMs = (uint)(1000 * (i + 1)),
                Deadband = 0.5 * (i + 1),
                Qos = (i % 3),
                Retain = (i % 2 == 0),
                PayloadMode = "JSON"
            });
        }

        var subConfigs = new List<MqttSubscriptionConfigDto>();
        for (int i = 0; i < 8; i++)
        {
            subConfigs.Add(new MqttSubscriptionConfigDto
            {
                Topic = $"factory/station{i + 1}/command",
                Qos = 1,
                QueueMode = MqttQueueMode.Fifo,
                IgnoreRetainedOnBoot = true,
                TimeoutMs = (uint)(5000 + i * 500),
                FailSafeAction = MqttFailSafeAction.ResetToDefault,
                Pins = new List<MqttPinBindingDto>
                {
                    new()
                    {
                        Id = $"Pin_{i}_0",
                        Label = "Start",
                        JsonPath = "cmd.start",
                        DataType = MqttDataType.Bool,
                        TargetTagIndex = (ushort)i
                    }
                }
            });
        }

        var brokerConfig = new MqttBrokerConfigDto
        {
            Enabled = true,
            Host = "10.0.0.100",
            Port = 1883,
            ClientId = "PLC-IIOT-01"
        };

        var willConfig = new MqttWillConfigDto
        {
            Enabled = true,
            Topic = "plant/status/lwt",
            Payload = "{\"alive\":false}",
            Qos = 1,
            Retain = true
        };

        var rules = new List<RuleRecordDto>
        {
            new()
            {
                TriggerTag = 0,
                TriggerType = SPLC_TriggerType.ON_RISE,
                ActionTag = 8,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionParam = 1,
                CompareOp = SPLC_CompareOp.GT,
                Enabled = true
            }
        };

        var logs = new List<string>();

        // Act: Ghi toàn bộ cấu hình 8 Pub + 8 Sub + Broker + LWT xuống thiết bị
        var deployResult = await writer.DeployRulesAsync(
            slaveId: 1,
            rules: rules,
            timers: null,
            counters: null,
            mqttConfigs: pubConfigs,
            brokerConfig: brokerConfig,
            mqttSubConfigs: subConfigs,
            modbusMasterConfigs: null,
            modbusMasterWriteConfigs: null,
            directWriteConfigs: null,
            modbusPortConfigs: null,
            slaveMapConfigs: null,
            tagDataTypes: new byte[128],
            dtuConfig: null,
            mqttWillConfig: willConfig,
            tlsCertificates: null,
            cancellationToken: default,
            progressLogger: logs.Add);

        // Assert: Nạp thành công tuyệt đối
        Assert.True(deployResult.IsSuccess, $"Deploy failed: {deployResult.ErrorCode} - {deployResult.ErrorMessage}");

        // Kiểm tra log ghi đủ 8 khối Pub (0x2000..0x28C0) và 8 khối Sub (0x3400..0x3780)
        for (int i = 0; i < 8; i++)
        {
            ushort expectedPubAddr = (ushort)(0x2000 + i * 320);
            ushort expectedSubAddr = (ushort)(0x3400 + i * 128);
            Assert.Contains(logs, l => l.Contains($"[MQTT PUB] Writing 320 registers to 0x{expectedPubAddr:X04} (Outbound Slot {i}, BlockKind=0)"));
            Assert.Contains(logs, l => l.Contains($"[MQTT SUB] Writing 128 registers to 0x{expectedSubAddr:X04} (Block {i})"));
        }

        // Kiểm tra log ghi Magic Commit 0xA5A5 tới 0x38E0
        Assert.Contains(logs, l => l.Contains("[MQTT COMMIT]") && l.Contains("0x38E0"));

        // Đọc ngược và đối soát 8 khối Pub từ Simulator
        var readbackPubs = await reader.ReadActiveMqttTelemetryConfigsAsync(slaveId: 1);
        Assert.Equal(8, readbackPubs.Count);
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal($"plant/line{i + 1}/telemetry", readbackPubs[i].Topic);
            Assert.Equal((uint)(1000 * (i + 1)), readbackPubs[i].IntervalMs);
        }

        // Đọc ngược và đối soát 8 khối Sub từ Simulator
        var readbackSubs = await reader.ReadActiveMqttSubscribeConfigsAsync(slaveId: 1);
        Assert.Equal(8, readbackSubs.Count);
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal($"factory/station{i + 1}/command", readbackSubs[i].Topic);
            Assert.Equal((uint)(5000 + i * 500), readbackSubs[i].TimeoutMs);
            Assert.Single(readbackSubs[i].Pins);
            Assert.Equal("cmd.start", readbackSubs[i].Pins[0].JsonPath);
        }

        // Đọc ngược Broker và Will
        var readbackBroker = await reader.ReadActiveMqttBrokerConfigAsync(slaveId: 1);
        Assert.NotNull(readbackBroker);
        Assert.Equal("10.0.0.100", readbackBroker!.Host);

        var readbackWill = await reader.ReadActiveMqttWillConfigAsync(slaveId: 1);
        Assert.NotNull(readbackWill);
        Assert.Equal("plant/status/lwt", readbackWill!.Topic);
    }

    [Fact]
    public async Task FaultInjection_WorstCasePayloadExceeds512Bytes_RejectedWithErrTooLong()
    {
        // Arrange: Simulator và Writer
        var client = new FakeModbusClient();
        await client.ConnectAsync("COM1");
        var writer = new RuleTableWriter(client);

        // Tạo 1 khối Pub có Worst-case vượt quá 512 bytes (45 placeholders {val} * 12 chars = 540 chars)
        var oversizedTemplate = "{\"vals\":[" + string.Join(",", System.Linq.Enumerable.Repeat("{val}", 45)) + "]}";
        var pubConfigs = new List<MqttTelemetryConfigDto>
        {
            new()
            {
                Topic = "plant/test/oversized",
                PublishMode = "Event",
                IntervalMs = 1000,
                PayloadMode = "Custom",
                CustomTemplate = oversizedTemplate
            }
        };

        var brokerConfig = new MqttBrokerConfigDto
        {
            Enabled = true,
            Host = "10.0.0.1",
            Port = 1883
        };

        // Act: Gửi cấu hình vi phạm xuống MCU
        var deployResult = await writer.DeployRulesAsync(
            slaveId: 1,
            rules: new List<RuleRecordDto>(),
            timers: null,
            counters: null,
            mqttConfigs: pubConfigs,
            brokerConfig: brokerConfig,
            mqttSubConfigs: null,
            modbusMasterConfigs: null,
            modbusMasterWriteConfigs: null,
            directWriteConfigs: null,
            modbusPortConfigs: null,
            slaveMapConfigs: null,
            tagDataTypes: new byte[128],
            dtuConfig: null,
            mqttWillConfig: null,
            tlsCertificates: null,
            cancellationToken: default);

        // Assert: Bị từ chối tại MCU với mã lỗi ERR_TOO_LONG (4)
        Assert.False(deployResult.IsSuccess);
        Assert.Equal((SPLC_ErrorCode)0x0004, deployResult.ErrorCode); // ERR_TOO_LONG
    }
}
