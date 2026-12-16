using System;
using System.Collections.Generic;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Protocol.Tests;

/// <summary>
/// Unit tests for Option A unified 16-slot Outbound codec (BlockKind = 0 MQTT_PUB vs BlockKind = 1 HTTP_CLIENT).
/// </summary>
public sealed class OutboundSlotCodecTests
{
    [Fact]
    public void EncodeHttpBlock_DecodeHttpBlock_87Url_95Headers_512TemplateAnd8Tags_RoundTripsLosslessly()
    {
        string url87 = "http://api.industrial-gateway.io/v2/telemetry/plants/line-01?" + new string('x', 26);
        string headers95 = "Authorization: Bearer " + new string('t', 73);
        string template512 = "{\"device\":\"{device}\",\"ts\":{ts},\"t\":{val1},\"extra\":\"" + new string('a', 459) + "\"}";

        Assert.Equal(87, url87.Length);
        Assert.Equal(95, headers95.Length);
        Assert.Equal(512, template512.Length);

        var dto = new HttpClientSlotConfigDto
        {
            BlockIndex = 9,
            Enabled = true,
            Method = DtuHttpMethod.Put,
            TriggerMode = DtuHttpTriggerMode.Periodic,
            PayloadMode = DtuPayloadMode.Custom,
            TimeoutSec = 25,
            PeriodicIntervalSec = 15,
            Url = url87,
            CustomHeaders = $"Content-Type: application/json\n{headers95}",
            CustomTemplate = template512,
            DataTagIndex = 20,
            TrigTagIndex = 10,
            BusyTagIndex = 11,
            DoneTagIndex = 12,
            ErrorTagIndex = 13,
            StatusCodeTagIndex = 14,
            Fields = new List<HttpClientFieldSlotDto>
            {
                new("temperature_c", "", 20),
                new("pressure_bar", "", 21),
                new("flow_rate_lpm", "", 22),
                new("motor_rpm", "", 23),
                new("vibration_mm_s", "", 24),
                new("voltage_v", "", 25),
                new("current_a", "", 26),
                new("power_kw", "", 27)
            }
        };

        var regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        MqttTelemetryCodec.EncodeHttpBlock(dto, regs, httpBodyMaxChars: 512, httpUrlMaxChars: 87);

        var hdrRegs = new ushort[48];
        MqttTelemetryCodec.EncodeHttpHeadersWindow(dto.CustomHeaders, hdrRegs, maxChars: 95);

        Assert.Equal(ModbusRegisterMap.OutboundBlockKindHttpClient, MqttTelemetryCodec.ReadOutboundBlockKind(regs[0]));
        Assert.Equal((ushort)0, regs[17]);

        var decoded = MqttTelemetryCodec.DecodeHttpBlock(regs, 9);
        decoded.CustomHeaders = MqttTelemetryCodec.DecodeHttpHeadersWindow(hdrRegs);

        Assert.Equal(9, decoded.BlockIndex);
        Assert.True(decoded.Enabled);
        Assert.Equal(DtuHttpMethod.Put, decoded.Method);
        Assert.Equal(DtuHttpTriggerMode.Periodic, decoded.TriggerMode);
        Assert.Equal(DtuPayloadMode.Custom, decoded.PayloadMode);
        Assert.Equal((ushort)25, decoded.TimeoutSec);
        Assert.Equal((ushort)15, decoded.PeriodicIntervalSec);
        Assert.Equal(url87, decoded.Url);
        Assert.Equal($"Content-Type: application/json\n{headers95}", decoded.CustomHeaders);
        Assert.Equal(template512, decoded.CustomTemplate);
        Assert.Equal((ushort)20, decoded.DataTagIndex);
        Assert.Equal((ushort)10, decoded.TrigTagIndex);
        Assert.Equal((ushort)11, decoded.BusyTagIndex);
        Assert.Equal((ushort)12, decoded.DoneTagIndex);
        Assert.Equal((ushort)13, decoded.ErrorTagIndex);
        Assert.Equal((ushort)14, decoded.StatusCodeTagIndex);
        Assert.Equal(8, decoded.Fields.Count);
        Assert.Equal((ushort)20, decoded.Fields[0].TagIndex);
        Assert.Equal((ushort)27, decoded.Fields[7].TagIndex);
    }

    [Fact]
    public void PayloadTemplateParser_FlatJson_RoundTripsToFields_AndNestedJsonStaysCustom()
    {
        string tmpl = PayloadTemplateParser.BuildFlatJsonTemplate(
            includeDevice: true,
            includeTimestamp: true,
            wrapValues: true,
            fieldKeys: new[] { "temp", "pressure" });

        Assert.Equal("{\"device\":\"{device}\",\"ts\":{ts},\"values\":{\"temp\":{val1},\"pressure\":{val2}}}", tmpl);

        Assert.True(PayloadTemplateParser.TryParseToFields(tmpl, new ushort[] { 12, 15 }, out var parsed));
        Assert.NotNull(parsed);
        Assert.True(parsed!.IncludeDevice);
        Assert.True(parsed.IncludeTimestamp);
        Assert.True(parsed.WrapValues);
        Assert.Equal(2, parsed.Fields.Count);
        Assert.Equal("temp", parsed.Fields[0].Key);
        Assert.Equal((ushort)12, parsed.Fields[0].TagIndex);
        Assert.Equal("pressure", parsed.Fields[1].Key);
        Assert.Equal((ushort)15, parsed.Fields[1].TagIndex);

        // Nested custom object must return false so F6 opens in Custom Template
        string nested = "{\"meta\":{\"id\":1},\"temp\":{val1}}";
        Assert.False(PayloadTemplateParser.TryParseToFields(nested, new ushort[] { 12 }, out _));
    }

    [Fact]
    public void EncodeBlock_MqttPub_AlwaysPreservesBlockKindZero()
    {
        var mqtt = new MqttTelemetryConfigDto
        {
            Topic = "plant/line1/status",
            PublishMode = "Periodic",
            IntervalMs = 2000,
            PayloadMode = "JSON",
            Qos = 1,
            Retain = true
        };

        var regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        MqttTelemetryCodec.EncodeBlock(mqtt, regs);

        Assert.Equal(ModbusRegisterMap.OutboundBlockKindMqttPub, MqttTelemetryCodec.ReadOutboundBlockKind(regs[0]));
        var decoded = MqttTelemetryCodec.DecodeBlock(regs);
        Assert.Equal("plant/line1/status", decoded.Topic);
    }
}
