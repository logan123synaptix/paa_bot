using System;
using SimplePLC.Protocol.Utils;
using Xunit;

namespace SimplePLC.Protocol.Tests;

/// <summary>
/// Unit tests for MQTT Worst-Case Payload Length Calculator.
/// Adheres to IEC 61508-3 SIL2/3 triad testing and hardware ground truth limits (max 512 bytes).
/// </summary>
public sealed class MqttWorstCaseCalculatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Calculate_NullOrEmpty_ReturnsZeros(string? template)
    {
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(0, result.StaticLength);
        Assert.Equal(0, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Fact]
    public void Calculate_LiteralString_ReturnsStringLength()
    {
        const string template = "{\"status\":\"ok\"}";
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(template.Length, result.StaticLength);
        Assert.Equal(template.Length, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Theory]
    [InlineData("{\"v\":{val}}", 11, 18)] // 6 literal chars + 12 = 18
    [InlineData("{\"v1\":{val1},\"v2\":{val2}}", 25, 37)] // 13 literal chars + 2*12 = 37
    [InlineData("{\"val\":{val1:2}}", 16, 20)] // 8 literal chars + 12 = 20
    [InlineData("{\"arr\":{vals}}", 14, 111)] // default 8 tags: 8 literal chars + (8*12 + 7 = 103) = 111
    public void Calculate_WithValPlaceholders_ReplacesWith12Chars(string template, int expectedStatic, int expectedWorstCase)
    {
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(expectedStatic, result.StaticLength);
        Assert.Equal(expectedWorstCase, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Theory]
    [InlineData(0, 8)]   // 0 tags => {vals} = 0 => 8 literal chars
    [InlineData(1, 20)]  // 1 tag  => 1*12 + 0 = 12 => 8 + 12 = 20
    [InlineData(2, 33)]  // 2 tags => 2*12 + 1 = 25 => 8 + 25 = 33
    [InlineData(8, 111)] // 8 tags => 8*12 + 7 = 103 => 8 + 103 = 111
    public void Calculate_WithValsTokenAndTagCount_AppliesFirmwareFormula(int tagCount, int expectedWorstCase)
    {
        var result = MqttPayloadLengthCalculator.Calculate("{\"arr\":{vals}}", tagCount);
        Assert.Equal(expectedWorstCase, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Theory]
    [InlineData("{\"tag\":{tag}}", 13, 13)] // 8 literal chars + 5 chars = 13
    [InlineData("{\"t1\":{tag1},\"t2\":{tag2}}", 25, 23)] // 13 literal chars + 2*5 = 23
    public void Calculate_WithTagPlaceholders_ReplacesWith5Chars(string template, int expectedStatic, int expectedWorstCase)
    {
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(expectedStatic, result.StaticLength);
        Assert.Equal(expectedWorstCase, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Fact]
    public void Calculate_WithTimestampPlaceholder_ReplacesWith10Chars()
    {
        const string template = "{\"time\":{ts}}";
        // literal: "{\"time\":}" = 9 chars. {ts} = 4 chars in template -> static 13.
        // worst-case: 9 + 10 = 19 chars.
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(13, result.StaticLength);
        Assert.Equal(19, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Fact]
    public void Calculate_WithDevicePlaceholder_ReplacesWith32Chars()
    {
        const string template = "{\"d\":{device}}";
        // literal: "{\"d\":}" = 6 chars. {device} = 8 chars in template -> static 14.
        // worst-case: 6 + 32 = 38 chars.
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(14, result.StaticLength);
        Assert.Equal(38, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Fact]
    public void Calculate_ComplexRealisticJson_CalculatesAccurateWorstCase()
    {
        // Realistic payload:
        // {"device":{device},"ts":{ts},"tag":{tag1},"val":{val1},"val2":{val2}}
        const string template = "{\"device\":{device},\"ts\":{ts},\"tag\":{tag1},\"val\":{val1},\"val2\":{val2}}";
        // Literals: "{\"device\":,\"ts\":,\"tag\":,\"val\":,\"val2\":}" = 41 chars
        // Placeholders:
        // {device} -> 32
        // {ts}     -> 10
        // {tag1}   -> 5
        // {val1}   -> 12
        // {val2}   -> 12
        // WorstCase = 39 + 32 + 10 + 5 + 12 + 12 = 110 chars.
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(template.Length, result.StaticLength);
        Assert.Equal(110, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Fact]
    public void Calculate_Exceeding512Bytes_FlagsIsExceededTrue()
    {
        // 40 val placeholders: 40 * 12 = 480 chars, plus literal chars > 33 chars -> total > 512
        string template = "{\"vals\":[" + string.Join(",", System.Linq.Enumerable.Repeat("{val}", 42)) + "]}";
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.True(result.WorstCaseLength > 512, $"Expected > 512 but got {result.WorstCaseLength}");
        Assert.True(result.IsExceeded);
    }

    [Fact]
    public void Calculate_Exact512Bytes_NotExceeded()
    {
        // Literal 512 chars with no placeholders
        string template = new string('A', 512);
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(512, result.StaticLength);
        Assert.Equal(512, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }

    [Fact]
    public void Calculate_UnclosedOrInvalidBraces_TreatsAsLiteral()
    {
        const string template = "{not_a_valid_token} {123} {";
        var result = MqttPayloadLengthCalculator.Calculate(template);

        Assert.Equal(template.Length, result.StaticLength);
        Assert.Equal(template.Length, result.WorstCaseLength);
        Assert.False(result.IsExceeded);
    }
}
