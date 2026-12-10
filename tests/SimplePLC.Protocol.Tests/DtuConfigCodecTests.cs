using System;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Protocol.Tests;

public sealed class DtuConfigCodecTests
{
    [Fact]
    public void MqttWillConfig_Roundtrip_ShouldPreserveAllFields()
    {
        // Arrange
        var original = new MqttWillConfigDto
        {
            Enabled = true,
            Topic = "plant/sensor/status",
            Payload = "{\"online\":false}",
            Qos = 2,
            Retain = true
        };

        var registers = new ushort[ModbusRegisterMap.MqttWillConfigRegisters];

        // Act
        MqttWillConfigCodec.Encode(original, registers);
        var decoded = MqttWillConfigCodec.Decode(registers);

        // Assert
        Assert.Equal(original.Enabled, decoded.Enabled);
        Assert.Equal(original.Topic, decoded.Topic);
        Assert.Equal(original.Payload, decoded.Payload);
        Assert.Equal(original.Qos, decoded.Qos);
        Assert.Equal(original.Retain, decoded.Retain);
    }

    [Fact]
    public void MqttWillConfig_ControlBits_ShouldBeCorrect()
    {
        var config = new MqttWillConfigDto
        {
            Enabled = true,
            Retain = true,
            Qos = 1 // bit 2: 1 << 2 = 4. 1 (en) + 2 (retain) + 4 (qos) = 7 (0x0007)
        };

        var registers = new ushort[ModbusRegisterMap.MqttWillConfigRegisters];
        MqttWillConfigCodec.Encode(config, registers);

        Assert.Equal(0x0007, registers[0]);
    }

    [Fact]
    public void DtuHttpConfig_Roundtrip_ShouldPreserveAllFields()
    {
        // Arrange
        var original = new DtuHttpConfigDto
        {
            Enabled = true,
            Method = DtuHttpMethod.Put,
            TimeoutSec = 15,
            PeriodicIntervalSec = 10,
            TriggerMode = DtuHttpTriggerMode.Periodic,
            Url = "https://api.factory-cloud.io/v1/telemetry",
            CustomHeaders = "Authorization: Bearer token123\nContent-Type: app/json"
        };

        var registers = new ushort[ModbusRegisterMap.DtuHttpConfigRegisters];

        // Act
        DtuConfigCodec.EncodeHttp(original, registers);
        var decoded = DtuConfigCodec.DecodeHttp(registers);

        // Assert
        Assert.Equal(original.Enabled, decoded.Enabled);
        Assert.Equal(original.Method, decoded.Method);
        Assert.Equal(original.TimeoutSec, decoded.TimeoutSec);
        Assert.Equal(original.PeriodicIntervalSec, decoded.PeriodicIntervalSec);
        Assert.Equal(original.TriggerMode, decoded.TriggerMode);
        Assert.Equal(original.Url, decoded.Url);
        Assert.Equal(original.CustomHeaders, decoded.CustomHeaders);
    }

    [Fact]
    public void DtuTcpConfig_Roundtrip_ShouldPreserveAllFields()
    {
        // Arrange
        var original = new DtuTcpConfigDto
        {
            Enabled = true,
            SocketMode = DtuTcpSocketMode.Server,
            RemoteHost = "dtu-gateway-cloud-staging.industrial-network.enterprise.io", // > 48 chars (58 chars)
            RemotePort = 502,
            LocalPort = 9000,
            ReconnectDelaySec = 3,
            HeartbeatIntervalSec = 20,
            HeartbeatPayload = "PING_MCU_DTU",
            RegistrationType = DtuTcpRegistrationType.OnConnect,
            RegistrationPayload = "REG:STATION_485"
        };

        var registers = new ushort[ModbusRegisterMap.DtuTcpConfigRegisters];

        // Act
        DtuConfigCodec.EncodeTcp(original, registers);
        var decoded = DtuConfigCodec.DecodeTcp(registers);

        // Assert
        Assert.Equal(original.Enabled, decoded.Enabled);
        Assert.Equal(original.SocketMode, decoded.SocketMode);
        Assert.Equal(original.RemoteHost, decoded.RemoteHost);
        Assert.Equal(original.RemotePort, decoded.RemotePort);
        Assert.Equal(original.LocalPort, decoded.LocalPort);
        Assert.Equal(original.ReconnectDelaySec, decoded.ReconnectDelaySec);
        Assert.Equal(original.HeartbeatIntervalSec, decoded.HeartbeatIntervalSec);
        Assert.Equal(original.HeartbeatPayload, decoded.HeartbeatPayload);
        Assert.Equal(original.RegistrationType, decoded.RegistrationType);
        Assert.Equal(original.RegistrationPayload, decoded.RegistrationPayload);
    }

    [Fact]
    public void DtuRoutingConfig_Roundtrip_ShouldPreserveAllFields()
    {
        // Arrange
        var original = new DtuConfigDto
        {
            Enabled = true,
            PortIndex = 2,
            SerialMode = DtuSerialMode.ModbusMaster,
            UplinkMode = DtuUplinkMode.Http,
            FrameTimeoutDelayMs = 35,
            MaxPacketSize = 1024,
            PayloadMode = DtuPayloadMode.Custom,
            PayloadFlags = 0x3F
        };

        var registers = new ushort[ModbusRegisterMap.DtuRoutingConfigRegisters];

        // Act
        DtuConfigCodec.EncodeRouting(original, registers);
        var decoded = new DtuConfigDto();
        DtuConfigCodec.DecodeRouting(registers, decoded);

        // Assert
        Assert.Equal(original.Enabled, decoded.Enabled);
        Assert.Equal(original.PortIndex, decoded.PortIndex);
        Assert.Equal(original.SerialMode, decoded.SerialMode);
        Assert.Equal(original.UplinkMode, decoded.UplinkMode);
        Assert.Equal(original.FrameTimeoutDelayMs, decoded.FrameTimeoutDelayMs);
        Assert.Equal(original.MaxPacketSize, decoded.MaxPacketSize);
        Assert.Equal(original.PayloadMode, decoded.PayloadMode);
        Assert.Equal(original.PayloadFlags, decoded.PayloadFlags);
    }

    [Fact]
    public void EncodeHttp_DecodeHttp_Boundary64UrlAnd56Headers_DoesNotOverlap()
    {
        string url64 = "https://api.factory-cloud.io/v2/telemetry/stations/00123456789ab";
        string headers56 = "Authorization: Bearer 1234567890abcdef1234567890abcdef12";
        Assert.Equal(64, url64.Length);
        Assert.Equal(56, headers56.Length);

        var original = new DtuHttpConfigDto
        {
            Enabled = true,
            Method = DtuHttpMethod.Put,
            TimeoutSec = 15,
            PeriodicIntervalSec = 30,
            TriggerMode = DtuHttpTriggerMode.Periodic,
            Url = url64,
            CustomHeaders = headers56
        };

        var registers = new ushort[ModbusRegisterMap.DtuHttpConfigRegisters];
        DtuConfigCodec.EncodeHttp(original, registers);
        var decoded = DtuConfigCodec.DecodeHttp(registers);

        Assert.Equal(url64, decoded.Url);
        Assert.Equal(headers56, decoded.CustomHeaders);
    }

    [Fact]
    public void EncodeTcp_DecodeTcp_Boundary64Host16Heartbeat32Reg_DoesNotOverlap()
    {
        string host64 = new string('h', 63) + "Z";
        string hb16 = new string('P', 15) + "Q";
        string reg32 = new string('R', 31) + "S";
        Assert.Equal(64, host64.Length);
        Assert.Equal(16, hb16.Length);
        Assert.Equal(32, reg32.Length);

        var original = new DtuTcpConfigDto
        {
            Enabled = true,
            SocketMode = DtuTcpSocketMode.Client,
            RemoteHost = host64,
            RemotePort = 9000,
            LocalPort = 5000,
            ReconnectDelaySec = 10,
            HeartbeatIntervalSec = 60,
            HeartbeatPayload = hb16,
            RegistrationType = DtuTcpRegistrationType.PrependToEveryPacket,
            RegistrationPayload = reg32
        };

        var registers = new ushort[ModbusRegisterMap.DtuTcpConfigRegisters];
        DtuConfigCodec.EncodeTcp(original, registers);
        var decoded = DtuConfigCodec.DecodeTcp(registers);

        Assert.Equal(host64, decoded.RemoteHost);
        Assert.Equal(hb16, decoded.HeartbeatPayload);
        Assert.Equal(reg32, decoded.RegistrationPayload);
    }

    [Fact]
    public void DtuRoutingConfig_HttpAndTcpTagIndices_RoundtripAndUnusedDefaults()
    {
        var original = new DtuConfigDto
        {
            Enabled = true,
            PortIndex = 1,
            SerialMode = DtuSerialMode.Transference,
            UplinkMode = DtuUplinkMode.Http,
            HttpBusyTagIndex = 20,
            HttpDoneTagIndex = 21,
            HttpErrorTagIndex = 22,
            TcpDoneTagIndex = 23,
            TcpErrorTagIndex = 24,
            HttpTrigTagIndex = 10,
            HttpStatusTagIndex = 30,
            TcpSendTagIndex = 11,
            TcpConnectedTagIndex = 25
        };

        var registers = new ushort[ModbusRegisterMap.DtuRoutingConfigRegisters];
        DtuConfigCodec.EncodeRouting(original, registers);

        Assert.Equal(10, registers[ModbusRegisterMap.DtuRoutingHttpTrigTagOffset]);
        Assert.Equal(30, registers[ModbusRegisterMap.DtuRoutingHttpStatusTagOffset]);
        Assert.Equal(11, registers[ModbusRegisterMap.DtuRoutingTcpSendTagOffset]);
        Assert.Equal(25, registers[ModbusRegisterMap.DtuRoutingTcpConnectedTagOffset]);

        var decoded = new DtuConfigDto();
        DtuConfigCodec.DecodeRouting(registers, decoded);

        Assert.Equal((ushort)10, decoded.HttpTrigTagIndex);
        Assert.Equal((ushort)30, decoded.HttpStatusTagIndex);
        Assert.Equal((ushort)11, decoded.TcpSendTagIndex);
        Assert.Equal((ushort)25, decoded.TcpConnectedTagIndex);

        // Verify null -> 0xFFFF -> null
        var emptyConfig = new DtuConfigDto { Enabled = true };
        Array.Clear(registers, 0, registers.Length);
        DtuConfigCodec.EncodeRouting(emptyConfig, registers);

        Assert.Equal(ModbusRegisterMap.TagIndexNone, registers[ModbusRegisterMap.DtuRoutingHttpTrigTagOffset]);
        Assert.Equal(ModbusRegisterMap.TagIndexNone, registers[ModbusRegisterMap.DtuRoutingHttpStatusTagOffset]);
        Assert.Equal(ModbusRegisterMap.TagIndexNone, registers[ModbusRegisterMap.DtuRoutingTcpSendTagOffset]);
        Assert.Equal(ModbusRegisterMap.TagIndexNone, registers[ModbusRegisterMap.DtuRoutingTcpConnectedTagOffset]);

        var decodedEmpty = new DtuConfigDto();
        DtuConfigCodec.DecodeRouting(registers, decodedEmpty);

        Assert.Null(decodedEmpty.HttpTrigTagIndex);
        Assert.Null(decodedEmpty.HttpStatusTagIndex);
        Assert.Null(decodedEmpty.TcpSendTagIndex);
        Assert.Null(decodedEmpty.TcpConnectedTagIndex);
    }
}
