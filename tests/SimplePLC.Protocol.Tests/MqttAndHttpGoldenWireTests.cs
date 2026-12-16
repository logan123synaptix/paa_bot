using SimplePLC.Domain.Validation;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Protocol.Utils;
using Xunit;

namespace SimplePLC.Protocol.Tests;

/// <summary>
/// Bộ kiểm thử theo Quy trình 4 Cổng (SPLC-SPEC-QA-002) cho tầng Giao thức &amp; Kiểm định MQTT/HTTP:
/// Golden Wire Register/Byte Assertions, Anti-Self-Mocking, Biên 32B/64B/512B và Fault Injection.
/// </summary>
public sealed class MqttAndHttpGoldenWireTests
{
    [Fact]
    public void MqttTelemetryCodec_EncodeBlock_MatchesGoldenWireRegisterLayout()
    {
        var dto = new MqttTelemetryConfigDto
        {
            PublishMode = "Cyclic",
            PayloadMode = "Custom",
            Qos = 1,
            Retain = true,
            EnTagIndex = 12,
            IntervalMs = 0x0001_05F0, // 67056 ms (distinct high/low words)
            Deadband = 2.5,
            Topic = "spx/line1/temp",
            CustomTemplate = "{\"v\":{val}}",
            Fields =
            [
                new MqttPayloadFieldDto { TagIndex = 35 }
            ]
        };

        ushort[] regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        MqttTelemetryCodec.EncodeBlock(dto, regs);

        // Offset +0: Enabled(bit0=1) | Mode=2(bit1..2 -> 0x0004) | QoS=1(bit3..4 -> 0x0008) | Retain(bit5 -> 0x0020) | Custom=2(bit6..7 -> 0x0080)
        ushort expectedControl = 0x0001 | 0x0004 | 0x0008 | 0x0020 | 0x0080;
        Assert.Equal(expectedControl, regs[0]);
        Assert.Equal((ushort)12, regs[1]);
        // Offset +2..+3: Big-Endian uint32 0x000105F0
        Assert.Equal((ushort)0x0001, regs[2]);
        Assert.Equal((ushort)0x05F0, regs[3]);
        // Offset +4..+5: Float32 2.5f = 0x40200000
        Assert.Equal((ushort)0x4020, regs[4]);
        Assert.Equal((ushort)0x0000, regs[5]);
        // Offset +6: TagCount = 1
        Assert.Equal((ushort)1, regs[6]);
        Assert.Equal((ushort)35, regs[7]);
    }

    [Fact]
    public void MqttSubscriptionCodec_EncodeBlock_MatchesGoldenWireRegisterLayout()
    {
        var dto = new MqttSubscriptionConfigDto
        {
            Qos = 2,
            QueueMode = MqttQueueMode.Fifo,
            IgnoreRetainedOnBoot = true,
            FailSafeAction = MqttFailSafeAction.ResetToDefault,
            TimeoutMs = 0x0000_2710, // 10,000 ms
            ValidTagIndex = 48,
            ErrorTagIndex = 49,
            Topic = "spx/+/cmd",
            Pins =
            [
                new MqttPinBindingDto { JsonPath = "cmd", TargetTagIndex = 18 }
            ]
        };

        ushort[] regs = new ushort[ModbusRegisterMap.MqttSubscribeRegistersPerBlock];
        MqttSubscriptionCodec.EncodeBlock(dto, regs);

        Assert.Equal((ushort)1, (ushort)(regs[0] & ModbusRegisterMap.MqttSubControlBitEnabled));
        Assert.Equal((ushort)0x0000, regs[1]);
        Assert.Equal((ushort)0x0000, regs[2]);
        Assert.Equal((ushort)0x2710, regs[3]);
        Assert.Equal((ushort)1, regs[4]);
        Assert.Equal((ushort)48, regs[ModbusRegisterMap.MqttSubValidTagOffset]);
        Assert.Equal((ushort)49, regs[ModbusRegisterMap.MqttSubErrorTagOffset]);
        Assert.Equal((ushort)0, regs[7]);
        // Packed ASCII "spx/+/cmd" at offset +8: 's' (0x73), 'p' (0x70) -> 0x7370
        Assert.Equal((ushort)0x7370, regs[8]);
    }

    [Fact]
    public void MqttBrokerConfigCodec_UseTlsFalse_ClearsSecurityFlagsOnWire()
    {
        var dto = new MqttBrokerConfigDto
        {
            Enabled = true,
            CleanSession = true,
            ProtocolVersion = 1,
            UseTls = false,
            UseMtls = true,
            IgnoreHostname = true,
            AllowSelfSigned = true,
            Port = 1883,
            KeepAliveSec = 45,
            Host = "broker.local",
            ClientId = "spx-01"
        };

        ushort[] regs = new ushort[ModbusRegisterMap.MqttBrokerConfigRegisters];
        MqttBrokerConfigCodec.Encode(dto, regs);

        Assert.Equal((ushort)0, (ushort)(regs[0] & ModbusRegisterMap.MqttBrokerControlBitUseTls));
        Assert.Equal((ushort)0, (ushort)(regs[0] & ModbusRegisterMap.MqttBrokerControlBitUseMtls));
        Assert.Equal((ushort)1883, regs[1]);
        Assert.Equal((ushort)45, regs[2]);
        Assert.Equal((ushort)0, regs[3]);
    }

    [Fact]
    public void MqttPayloadLengthCalculator_ValsAndUnitTokens_RespectContractAndOverflowLimit()
    {
        // {vals} with 8 tags = 8*12 + 7 = 103 chars; + 8 literal chars = 111
        var (_, worstVals8, _) = MqttPayloadLengthCalculator.Calculate("{\"v\":[{vals}]}", tagCount: 8);
        Assert.Equal(111, worstVals8);

        // {unit} is no longer expanded as a firmware token (treated as literal 6 chars)
        var (staticUnit, worstUnit, _) = MqttPayloadLengthCalculator.Calculate("{\"u\":\"{unit}\"}");
        Assert.Equal(staticUnit, worstUnit);

        string longTemplate = new string('a', 505) + "{val}";
        var (_, worstOverflow, exceeded) = MqttPayloadLengthCalculator.Calculate(longTemplate);
        Assert.True(worstOverflow > 512);
        Assert.True(exceeded);
    }

    [Theory]
    [InlineData("https://api.example.com/push", true)]
    [InlineData("ftp://invalid.example.com", false)]
    [InlineData("https://has space.example.com", false)]
    [InlineData("", false)]
    public void DtuEndpointValidator_ValidateHttpUrl_EnforcesContract(string url, bool expectedValid)
    {
        bool ok = DtuEndpointValidator.ValidateHttpUrl(url, out _);
        Assert.Equal(expectedValid, ok);
    }

    [Fact]
    public void MqttTelemetryCodec_EncodeHttpBlock_OptionA_MatchesGoldenWireRegisterLayout()
    {
        var dto = new HttpClientSlotConfigDto
        {
            BlockIndex = 3,
            Enabled = true,
            Method = DtuHttpMethod.Put,
            TriggerMode = DtuHttpTriggerMode.Periodic,
            PayloadMode = DtuPayloadMode.Custom,
            TimeoutSec = 15,
            PeriodicIntervalSec = 30,
            TrigTagIndex = 2,
            DataTagIndex = 12,
            BusyTagIndex = 20,
            DoneTagIndex = 8,
            ErrorTagIndex = 9,
            StatusCodeTagIndex = 32,
            Url = "https://api.spx.local/v1",
            CustomHeaders = "X-Key: 123",
            CustomTemplate = "{\"t\":{val}}",
            Fields =
            [
                new HttpClientFieldSlotDto("temp", "C", 13)
            ]
        };

        ushort[] regs = new ushort[320];
        MqttTelemetryCodec.EncodeHttpBlock(dto, regs);

        // Literal bitmask matching MQTT Pub PayloadMode (2 = Custom):
        // bit0=Enabled(0x0001) | bit1..2=Put(2<<1=0x0004) | bit3=Periodic(1<<3=0x0008) | bit4..5=Custom(2<<4=0x0020) | bit8..10=BlockKind_Http(1<<8=0x0100)
        Assert.Equal((ushort)0x012D, regs[0]);
        Assert.Equal((ushort)2, regs[1]);
        Assert.Equal((ushort)30, regs[2]);
        Assert.Equal((ushort)15, regs[3]);
        Assert.Equal((ushort)20, regs[4]);
        Assert.Equal((ushort)32, regs[5]);
        Assert.Equal((ushort)1, regs[6]);
        Assert.Equal((ushort)13, regs[7]); // TagIndices[0] = 13 (unified with MQTT_PUB)
        Assert.Equal((ushort)8, regs[15]);
        Assert.Equal((ushort)9, regs[16]);
        Assert.Equal((ushort)0, regs[17]); // +17 is tag_decimals = 0 (V3)

        // Packed Big-Endian ASCII starting bytes at unified V3 offsets:
        Assert.Equal((ushort)0, regs[18]);       // +18 Reserved = 0
        Assert.Equal((ushort)0, regs[19]);       // +19 Reserved = 0
        Assert.Equal((ushort)0x6874, regs[20]);  // "ht" in Url (+20..+63, 44 regs / 87 chars + NUL)
        Assert.Equal((ushort)0x7B22, regs[64]);  // "{\"" in CustomTemplate (+64..+319)
    }

    [Fact]
    public void MqttTelemetryCodec_EncodeHttpBlock_MapsMtlsCaSourceBitsAndTrimsUrlHeaders()
    {
        var dto = new HttpClientSlotConfigDto
        {
            Enabled = true,
            Method = DtuHttpMethod.Put,
            TriggerMode = DtuHttpTriggerMode.Periodic,
            PayloadMode = DtuPayloadMode.Custom,
            UseMtls = true,
            CaSource = 1,
            Url = "  http://api.synaptix.local/ingest  ",
            CustomHeaders = "  X-Test: 1  "
        };

        ushort[] regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        MqttTelemetryCodec.EncodeHttpBlock(dto, regs);

        ushort[] hdrRegs = new ushort[48];
        MqttTelemetryCodec.EncodeHttpHeadersWindow(dto.CustomHeaders, hdrRegs, maxChars: 95);

        Assert.Equal(1, MqttTelemetryCodec.ReadOutboundBlockKind(regs[0]));
        Assert.True((regs[0] & 0x0040) != 0); // b6 = UseMtls
        Assert.True((regs[0] & 0x0080) != 0); // b7 = CaSource

        var decoded = MqttTelemetryCodec.DecodeHttpBlock(regs);
        decoded.CustomHeaders = MqttTelemetryCodec.DecodeHttpHeadersWindow(hdrRegs);
        Assert.True(decoded.UseMtls);
        Assert.Equal((byte)1, decoded.CaSource);
        Assert.Equal("http://api.synaptix.local/ingest", decoded.Url);
        Assert.Equal("Content-Type: application/json\nX-Test: 1", decoded.CustomHeaders);

        // Verify default Content-Type: application/json is omitted on wire and restored on F6 decode
        ushort[] defaultCtRegs = new ushort[48];
        MqttTelemetryCodec.EncodeHttpHeadersWindow("Content-Type: application/json", defaultCtRegs, maxChars: 95);
        Assert.All(defaultCtRegs, r => Assert.Equal((ushort)0, r));
        Assert.Equal("Content-Type: application/json", MqttTelemetryCodec.DecodeHttpHeadersWindow(defaultCtRegs));
    }
}
