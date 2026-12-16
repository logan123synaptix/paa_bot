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
    public void ValidateHttpUrl_Boundary87And88_ValidatesCorrectly()
    {
        string url87 = "https://example.com/" + new string('a', 67);
        string url88 = "https://example.com/" + new string('a', 68);
        Assert.Equal(87, url87.Length);
        Assert.Equal(88, url88.Length);

        Assert.True(DtuEndpointValidator.ValidateHttpUrl(url87, out _));
        Assert.False(DtuEndpointValidator.ValidateHttpUrl(url88, out string err));
        Assert.Contains("87", err);
    }

    [Fact]
    public void ValidateHttpHeaders_Boundary95And96AndEmptyContentType_ValidatesCorrectly()
    {
        string headers95 = new string('H', 95);
        string headers96 = new string('H', 96);

        Assert.True(DtuEndpointValidator.ValidateHttpHeaders(headers95, out _));
        Assert.False(DtuEndpointValidator.ValidateHttpHeaders(headers96, out string err));
        Assert.Contains("95", err);

        Assert.False(DtuEndpointValidator.ValidateHttpHeaders("Content-Type:", out string emptyCtErr));
        Assert.Contains("Content-Type:", emptyCtErr);
        Assert.False(DtuEndpointValidator.ValidateHttpHeaders("Authorization: Bearer abc\nContent-Type:   ", out _));
        Assert.True(DtuEndpointValidator.ValidateHttpHeaders("Content-Type: text/plain\nAuthorization: Bearer abc", out _));
    }

    [Fact]
    public void ValidateTcpHost_Boundary63And64_ValidatesCorrectly()
    {
        string host63 = new string('h', 63);
        string host64 = new string('h', 64);

        Assert.True(DtuEndpointValidator.ValidateTcpHost(host63, out _));
        Assert.False(DtuEndpointValidator.ValidateTcpHost(host64, out string err));
        Assert.Contains("63", err);
        Assert.False(DtuEndpointValidator.ValidateTcpHost("   ", out _));
    }

    [Theory]
    [InlineData("192.168.1.100", true)]
    [InlineData("broker_01.my-factory.local", true)]
    [InlineData("10.0.0.1:8888", false)]
    [InlineData("http://api.local", false)]
    [InlineData("192.168..1", false)]
    [InlineData("::1", false)]
    [InlineData("-badhost.com", false)]
    [InlineData("badhost.com.", false)]
    public void ValidateTcpHost_FirmwareV4FormatRules_EnforcesStrictHostnameAndIpv4(string host, bool expectedValid)
    {
        bool actual = DtuEndpointValidator.ValidateTcpHost(host, out string err, isVietnamese: false);
        Assert.Equal(expectedValid, actual);
        if (!expectedValid)
        {
            Assert.False(string.IsNullOrEmpty(err));
        }
    }

    [Fact]
    public void ValidateTcpHeartbeat_Boundary15And16_ValidatesCorrectly()
    {
        Assert.True(DtuEndpointValidator.ValidateTcpHeartbeat(new string('P', 15), out _));
        Assert.False(DtuEndpointValidator.ValidateTcpHeartbeat(new string('P', 16), out string err));
        Assert.Contains("15", err);
    }

    [Fact]
    public void ValidateTcpRegistration_Boundary31And32_ValidatesCorrectly()
    {
        Assert.True(DtuEndpointValidator.ValidateTcpRegistration(new string('R', 31), out _));
        Assert.False(DtuEndpointValidator.ValidateTcpRegistration(new string('R', 32), out string err));
        Assert.Contains("31", err);
    }
}
