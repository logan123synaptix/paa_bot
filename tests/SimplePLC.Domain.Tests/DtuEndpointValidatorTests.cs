using SimplePLC.Domain.Validation;
using Xunit;

namespace SimplePLC.Domain.Tests;

/// <summary>
/// Unit tests Triad (Happy Path, Boundary, Fault Injection) cho <see cref="DtuEndpointValidator"/>.
/// </summary>
public class DtuEndpointValidatorTests
{
    [Fact]
    public void ValidateHttpUrl_NominalAnd64CharBoundary_ReturnsTrue()
    {
        string url64 = "https://api.factory-cloud.io/v2/telemetry/stations/00123456789ab";
        Assert.Equal(64, url64.Length);

        Assert.True(DtuEndpointValidator.ValidateHttpUrl(url64, out string err));
        Assert.Equal(string.Empty, err);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://invalid.com/data")]
    [InlineData("https://example.com/with space")]
    [InlineData("https://example.com/tiếng_việt")]
    public void ValidateHttpUrl_InvalidInputs_ReturnsFalse(string url)
    {
        Assert.False(DtuEndpointValidator.ValidateHttpUrl(url, out string err));
        Assert.NotEmpty(err);
    }

    [Fact]
    public void ValidateHttpUrl_Over128Chars_ReturnsFalse()
    {
        string url129 = "https://example.com/" + new string('a', 109);
        Assert.Equal(129, url129.Length);

        Assert.False(DtuEndpointValidator.ValidateHttpUrl(url129, out string err));
        Assert.Contains("128", err);
    }

    [Fact]
    public void ValidateHttpHeaders_Boundary128And129_ValidatesCorrectly()
    {
        string headers128 = new string('H', 128);
        string headers129 = new string('H', 129);

        Assert.True(DtuEndpointValidator.ValidateHttpHeaders(headers128, out _));
        Assert.False(DtuEndpointValidator.ValidateHttpHeaders(headers129, out string err));
        Assert.Contains("128", err);
    }

    [Fact]
    public void ValidateTcpHost_Boundary64And65_ValidatesCorrectly()
    {
        string host64 = new string('h', 64);
        string host65 = new string('h', 65);

        Assert.True(DtuEndpointValidator.ValidateTcpHost(host64, out _));
        Assert.False(DtuEndpointValidator.ValidateTcpHost(host65, out string err));
        Assert.Contains("64", err);
        Assert.False(DtuEndpointValidator.ValidateTcpHost("   ", out _));
    }

    [Fact]
    public void ValidateTcpHeartbeat_Boundary16And17_ValidatesCorrectly()
    {
        Assert.True(DtuEndpointValidator.ValidateTcpHeartbeat(new string('P', 16), out _));
        Assert.False(DtuEndpointValidator.ValidateTcpHeartbeat(new string('P', 17), out string err));
        Assert.Contains("16", err);
    }

    [Fact]
    public void ValidateTcpRegistration_Boundary32And33_ValidatesCorrectly()
    {
        Assert.True(DtuEndpointValidator.ValidateTcpRegistration(new string('R', 32), out _));
        Assert.False(DtuEndpointValidator.ValidateTcpRegistration(new string('R', 33), out string err));
        Assert.Contains("32", err);
    }
}
