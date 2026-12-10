using System.Collections.Generic;
using SimplePLC.Application.Logic.Compilation;
using Xunit;

namespace SimplePLC.Application.Tests;

/// <summary>
/// Unit tests for <see cref="CommunicationCapacityPolicy"/> enforcing Option A shared 16-slot Outbound
/// (MQTT_PUB + HTTP_CLIENT &lt;= 16) and 8-slot MQTT_SUB (&lt;= 8) capacity limits.
/// </summary>
public sealed class CommunicationCapacityPolicyTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(8, 8, 8)]
    [InlineData(16, 0, 8)]
    [InlineData(0, 16, 8)]
    [InlineData(10, 6, 4)]
    public void Validate_WithinCapacity_ReturnsTrueAndNoDiagnostics(int pub, int http, int sub)
    {
        var diagnostics = new List<CompileDiagnostic>();

        bool valid = CommunicationCapacityPolicy.Validate(pub, http, sub, diagnostics);

        Assert.True(valid);
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(10, 7, 0)]
    [InlineData(17, 0, 0)]
    [InlineData(0, 17, 0)]
    public void Validate_OutboundExceeds16_ReturnsFalseWithOutboundError(int pub, int http, int sub)
    {
        var diagnostics = new List<CompileDiagnostic>();

        bool valid = CommunicationCapacityPolicy.Validate(pub, http, sub, diagnostics);

        Assert.False(valid);
        Assert.Contains(diagnostics, d =>
            d.Code == CommunicationCapacityPolicy.ErrOutboundCapacityExceeded &&
            d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validate_MqttSubExceeds8_ReturnsFalseWithSubError()
    {
        var diagnostics = new List<CompileDiagnostic>();

        bool valid = CommunicationCapacityPolicy.Validate(4, 4, 9, diagnostics);

        Assert.False(valid);
        Assert.Contains(diagnostics, d =>
            d.Code == CommunicationCapacityPolicy.ErrMqttSubCapacityExceeded &&
            d.Severity == DiagnosticSeverity.Error);
    }
}
