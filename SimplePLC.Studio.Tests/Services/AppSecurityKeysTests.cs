using SimplePLC.Studio.Services;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm tra tính hợp lệ của bộ khóa cố định <see cref="AppSecurityKeys"/> dùng cho Secure Tunnel v2.0.
/// </summary>
public sealed class AppSecurityKeysTests
{
    [Fact]
    public void AppSecurityKeys_HasExpectedLengthsAndNonZeroEntropy()
    {
#if DEBUG
        Assert.Equal(32, AppSecurityKeys.VendorSecret.Length);
        Assert.Contains(AppSecurityKeys.VendorSecret, b => b != 0);
#else
        Assert.Null(typeof(AppSecurityKeys).GetField(
            "VendorSecret",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static));
#endif
        Assert.Equal(64, AppSecurityKeys.RootCaPublicKeyXY.Length);
        Assert.Contains(AppSecurityKeys.RootCaPublicKeyXY, b => b != 0);
    }
}
