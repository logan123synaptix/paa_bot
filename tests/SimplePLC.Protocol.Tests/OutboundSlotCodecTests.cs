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
    public void EncodeHttpBlock_DecodeHttpBlock_128ByteUrlHeadersTemplateAnd8Fields_RoundTripsLosslessly()
    {
        string url128 = "https://api.industrial-gateway.io/v2/telemetry/plants/line-01/sensors/stream?" + new string('x', 51);
        string headers128 = "Authorization: Bearer " + new string('t', 106);
        string template128 = "{\"device\":\"{device}\",\"ts\":{ts},\"val\":{val},\"extra\":\"" + new string('a', 74) + "\"}";

        Assert.Equal(128, url128.Length);
        Assert.Equal(128, headers128.Length);
        Assert.Equal(128, template128.Length);

        var dto = new HttpClientSlotConfigDto
        {
            BlockIndex = 9,
            Enabled = true,
            Method = DtuHttpMethod.Put,
            TriggerMode = DtuHttpTriggerMode.Periodic,
            PayloadMode = DtuPayloadMode.Custom,
            TimeoutSec = 25,
            PeriodicIntervalSec = 15,
            Url = url128,
            CustomHeaders = headers128,
            CustomTemplate = template128,
            DataTagIndex = 42,
            TrigTagIndex = 10,
            BusyTagIndex = 11,
            DoneTagIndex = 12,
            ErrorTagIndex = 13,
            StatusCodeTagIndex = 14,
            Fields = new List<HttpClientFieldSlotDto>
            {
                new("temperature_c", "degC", 20),
                new("pressure_bar", "bar", 21),
                new("flow_rate_lpm", "L/m", 22),
                new("motor_rpm", "rpm", 23),
                new("vibration_mm_s", "mm/s", 24),
                new("voltage_v", "V", 25),
                new("current_a", "A", 26),
                new("power_kw", "kW", 27)
            }
        };

        var regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        MqttTelemetryCodec.EncodeHttpBlock(dto, regs);

        Assert.Equal(ModbusRegisterMap.OutboundBlockKindHttpClient, MqttTelemetryCodec.ReadOutboundBlockKind(regs[0]));

        var decoded = MqttTelemetryCodec.DecodeHttpBlock(regs, 9);
        Assert.Equal(9, decoded.BlockIndex);
        Assert.True(decoded.Enabled);
        Assert.Equal(DtuHttpMethod.Put, decoded.Method);
        Assert.Equal(DtuHttpTriggerMode.Periodic, decoded.TriggerMode);
        Assert.Equal(DtuPayloadMode.Custom, decoded.PayloadMode);
        Assert.Equal((ushort)25, decoded.TimeoutSec);
        Assert.Equal((ushort)15, decoded.PeriodicIntervalSec);
        Assert.Equal(url128, decoded.Url);
        Assert.Equal(headers128, decoded.CustomHeaders);
        Assert.Equal(template128, decoded.CustomTemplate);
        Assert.Equal((ushort)42, decoded.DataTagIndex);
        Assert.Equal((ushort)10, decoded.TrigTagIndex);
        Assert.Equal((ushort)11, decoded.BusyTagIndex);
        Assert.Equal((ushort)12, decoded.DoneTagIndex);
        Assert.Equal((ushort)13, decoded.ErrorTagIndex);
        Assert.Equal((ushort)14, decoded.StatusCodeTagIndex);
        Assert.Equal(8, decoded.Fields.Count);
        Assert.Equal("temperature_c", decoded.Fields[0].Key);
        Assert.Equal("degC", decoded.Fields[0].Unit);
        Assert.Equal((ushort)20, decoded.Fields[0].TagIndex);
        Assert.Equal("power_kw", decoded.Fields[7].Key);
        Assert.Equal("kW", decoded.Fields[7].Unit);
        Assert.Equal((ushort)27, decoded.Fields[7].TagIndex);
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
