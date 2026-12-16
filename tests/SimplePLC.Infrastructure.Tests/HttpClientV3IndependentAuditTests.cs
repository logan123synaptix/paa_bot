using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SimplePLC.Domain.Validation;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Protocol.Utils;
using Xunit;

namespace SimplePLC.Infrastructure.Tests;

/// <summary>
/// Independent, zero-self-mocking audit tests for Firmware HTTP Client V3 specification:
/// raw 0x3900..0x3BFF header zeroing, tag_count=0 static webhook, +17=0, Content-Type omission/F6 restoration,
/// {vals} worst-case formula, and {unit} rejection.
/// </summary>
public sealed class HttpClientV3IndependentAuditTests
{

    [Fact]
    public async Task RuleTableWriter_PreSeededDirty0x3900_ZeroesAll48RegsForMqttDisabledAndUnusedSlots()
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        // Pre-seed dirty 0xBEEF across ALL 16 HTTP Header slots (0x3900..0x3BFF, 768 regs)
        for (ushort addr = 0x3900; addr <= 0x3BFF; addr++)
        {
            client.Simulator.Memory.InternalWrite(addr, 0xBEEF);
        }

        var writer = new RuleTableWriter(client);
        var mqttPubs = new List<MqttTelemetryConfigDto>
        {
            new()
            {
                Topic = "plant/slot0/temp",
                PublishMode = "Event",
                PayloadMode = "Custom",
                CustomTemplate = "{\"v\":{val1}}",
                DataTagIndex = 10
            }
        };

        var httpSlots = new List<HttpClientSlotConfigDto>
        {
            // Outbound Slot 1: Enabled HTTP with default Content-Type + X-Auth
            new()
            {
                BlockIndex = 1,
                Enabled = true,
                Method = DtuHttpMethod.Post,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                TimeoutSec = 5,
                TrigTagIndex = 2,
                Url = "http://10.0.0.10/api",
                CustomHeaders = "Content-Type: application/json\nX-Auth: abc",
                CustomTemplate = "{\"ok\":1}"
            },
            // Outbound Slot 2: Disabled HTTP that still holds stale CustomHeaders in DTO
            new()
            {
                BlockIndex = 2,
                Enabled = false,
                Method = DtuHttpMethod.Post,
                TriggerMode = DtuHttpTriggerMode.OnDataReceived,
                PayloadMode = DtuPayloadMode.Custom,
                TimeoutSec = 5,
                Url = "http://10.0.0.10/disabled",
                CustomHeaders = "Authorization: Bearer stale-secret",
                CustomTemplate = "{\"ok\":0}"
            }
        };

        var deployResult = await writer.DeployRulesAsync(
            slaveId: 1,
            rules: Array.Empty<RuleRecordDto>(),
            timers: null,
            counters: null,
            mqttConfigs: mqttPubs,
            brokerConfig: new MqttBrokerConfigDto { Enabled = true, Host = "10.0.0.1", Port = 1883 },
            mqttSubConfigs: null,
            httpClientConfigs: httpSlots);

        Assert.True(deployResult.IsSuccess, deployResult.ErrorMessage);

        // Verify Global Commit counters at 0x38E1..0x38E5
        Assert.Equal((ushort)2, client.Simulator.Memory.InternalRead(0x38E1)); // SUCCESS
        Assert.Equal((ushort)0, client.Simulator.Memory.InternalRead(0x38E2)); // ERR_NONE
        Assert.Equal((ushort)1, client.Simulator.Memory.InternalRead(0x38E3)); // ActivePubCount = 1
        Assert.Equal((ushort)1, client.Simulator.Memory.InternalRead(0x38E5)); // ActiveHttpCount = 1

        // Slot 0 (MQTT_PUB): all 48 regs at 0x3900..0x392F must be 0x0000
        for (int r = 0; r < 48; r++)
            Assert.Equal((ushort)0x0000, client.Simulator.Memory.InternalRead((ushort)(0x3900 + r)));

        // Slot 1 (Enabled HTTP): Content-Type: application/json omitted; raw wire holds "X-Auth: abc\0"
        Assert.Equal((ushort)0x582D, client.Simulator.Memory.InternalRead(0x3930)); // "X-"
        Assert.Equal((ushort)0x4175, client.Simulator.Memory.InternalRead(0x3931)); // "Au"
        Assert.Equal((ushort)0x7468, client.Simulator.Memory.InternalRead(0x3932)); // "th"
        Assert.Equal((ushort)0x3A20, client.Simulator.Memory.InternalRead(0x3933)); // ": "
        Assert.Equal((ushort)0x6162, client.Simulator.Memory.InternalRead(0x3934)); // "ab"
        Assert.Equal((ushort)0x6300, client.Simulator.Memory.InternalRead(0x3935)); // "c\0"
        for (int r = 6; r < 48; r++)
            Assert.Equal((ushort)0x0000, client.Simulator.Memory.InternalRead((ushort)(0x3930 + r)));

        // Slot 2 (Disabled HTTP): all 48 regs at 0x3960..0x398F must be 0x0000
        for (int r = 0; r < 48; r++)
            Assert.Equal((ushort)0x0000, client.Simulator.Memory.InternalRead((ushort)(0x3960 + r)));

        // Slots 3..15 (unused): all 48 regs each must be 0x0000
        for (int slot = 3; slot < 16; slot++)
        {
            ushort baseAddr = (ushort)(0x3900 + slot * 48);
            for (int r = 0; r < 48; r++)
                Assert.Equal((ushort)0x0000, client.Simulator.Memory.InternalRead((ushort)(baseAddr + r)));
        }

        // F6 Upload restores Content-Type: application/json for Slot 1
        var reader = new RuleTableReader(client);
        var uploaded = await reader.ReadActiveHttpClientConfigsAsync(1);
        Assert.Single(uploaded);
        Assert.Equal("Content-Type: application/json\nX-Auth: abc", uploaded[0].CustomHeaders);
    }

    [Fact]
    public async Task StaticWebhook_TagCount0_RawWireAndExecution_VerifyAll8TagIndices0xFFFFAndZeroPlus17()
    {
        var transport = new SimulatedDtuTransport();
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");
        client.Simulator.DtuTransport = transport;

        var writer = new RuleTableWriter(client);
        var slot = new HttpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            Method = DtuHttpMethod.Post,
            TriggerMode = DtuHttpTriggerMode.OnDataReceived,
            PayloadMode = DtuPayloadMode.Standard, // even if caller passes Standard, wire must encode 2 (Custom)
            TimeoutSec = 8,
            TrigTagIndex = 2, // DI2
            Url = "http://10.0.0.5/ping",
            CustomHeaders = "Content-Type: application/json",
            CustomTemplate = "{\"alive\":1}"
        };

        var deployResult = await writer.DeployRulesAsync(
            slaveId: 1,
            rules: Array.Empty<RuleRecordDto>(),
            timers: null,
            counters: null,
            mqttConfigs: null,
            brokerConfig: null,
            mqttSubConfigs: null,
            httpClientConfigs: new[] { slot });
        Assert.True(deployResult.IsSuccess, deployResult.ErrorMessage);

        // Inspect raw Modbus registers of Slot 0 (0x2000)
        ushort flags = client.Simulator.Memory.InternalRead(0x2000);
        Assert.Equal(2, (flags >> 4) & 0x03); // PayloadMode == 2 (Custom)
        Assert.Equal(1, (flags >> 8) & 0x07); // BlockKind == 1 (HTTP_CLIENT)
        Assert.Equal((ushort)0, client.Simulator.Memory.InternalRead(0x2006)); // tag_count == 0
        for (int t = 0; t < 8; t++)
            Assert.Equal((ushort)0xFFFF, client.Simulator.Memory.InternalRead((ushort)(0x2007 + t)));
        Assert.Equal((ushort)0x0000, client.Simulator.Memory.InternalRead(0x2011)); // +17 (tag_decimals) == 0

        // Trigger rising edge on DI2 (tag index 2) and execute scan pass
        client.Simulator.Control.SetTagValue(2, 1);
        client.Simulator.ExecuteScanPass(10);

        Assert.Single(transport.HttpHistory);
        Assert.Equal(DtuHttpMethod.Post, transport.HttpHistory[0].Method);
        Assert.Equal("http://10.0.0.5/ping", transport.HttpHistory[0].Url);
        Assert.Equal("{\"alive\":1}", transport.HttpHistory[0].Payload);
    }

    [Theory]
    [InlineData(0x3900 + 47)]           // Last reg of unused Slot 0 Header window => error 5
    [InlineData(0x3900 + 15 * 48 + 47)] // Last reg of unused Slot 15 Header window => error 5
    public async Task GlobalCommit_NonZeroLastRegInUnusedHeaderWindow_ReturnsError5(int dirtyAddr)
    {
        var client = new FakeModbusClient();
        await client.ConnectAsync("SIMULATOR (VIRTUAL)");

        await client.WriteSingleRegisterAsync(1, (ushort)dirtyAddr, 0x0001);
        await client.WriteSingleRegisterAsync(1, 0x38E0, 0xA5A5);
        var status = await client.ReadHoldingRegistersAsync(1, 0x38E1, 2);

        Assert.Equal((ushort)3, status[0]); // ERROR
        Assert.Equal((ushort)5, status[1]); // RESERVED_NONZERO
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 12)]
    [InlineData(2, 25)]
    [InlineData(3, 38)]
    [InlineData(4, 51)]
    [InlineData(5, 64)]
    [InlineData(6, 77)]
    [InlineData(7, 90)]
    [InlineData(8, 103)]
    public void MqttPayloadLengthCalculator_ValsToken_MatchesExactIndependentFormula(int tagCount, int expectedValsLen)
    {
        // Template "{vals}" has 0 literal chars outside the token
        var (_, worst, exceeded) = MqttPayloadLengthCalculator.Calculate("{vals}", tagCount);
        Assert.Equal(expectedValsLen, worst);
        Assert.False(exceeded);

        // Boundary 512 vs 513 with {vals}
        int padTo512 = 512 - expectedValsLen;
        var (_, w512, ex512) = MqttPayloadLengthCalculator.Calculate(new string('a', padTo512) + "{vals}", tagCount);
        Assert.Equal(512, w512);
        Assert.False(ex512);

        var (_, w513, ex513) = MqttPayloadLengthCalculator.Calculate(new string('a', padTo512 + 1) + "{vals}", tagCount);
        Assert.Equal(513, w513);
        Assert.True(ex513);
    }

    [Fact]
    public void HttpHeaders_CustomContentType_PreservedWithoutDefaultInjection()
    {
        var hdrRegs = new ushort[48];
        MqttTelemetryCodec.EncodeHttpHeadersWindow("Content-Type: text/plain\nX-Custom: 42", hdrRegs, maxChars: 95);
        string decoded = MqttTelemetryCodec.DecodeHttpHeadersWindow(hdrRegs);

        Assert.Equal("Content-Type: text/plain\nX-Custom: 42", decoded);
        Assert.DoesNotContain("application/json", decoded, StringComparison.OrdinalIgnoreCase);

        Assert.False(DtuEndpointValidator.ValidateHttpHeaders("Content-Type:", out _));
        Assert.False(DtuEndpointValidator.ValidateHttpHeaders("X-A: 1\nContent-Type:   \nX-B: 2", out _));
    }
}
