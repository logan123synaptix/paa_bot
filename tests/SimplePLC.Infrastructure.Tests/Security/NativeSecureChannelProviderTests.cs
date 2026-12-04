using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Tests.Security;

public sealed class NativeSecureChannelProviderTests
{
    private static readonly byte[] TestVendorSecret = Enumerable.Range(0x11, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public void CreateBestAvailable_ReturnsValidISecureChannelProvider()
    {
        using var provider = NativeSecureChannelProvider.CreateBestAvailable(nativeFlags: 1) as IDisposable;
        Assert.NotNull(provider);
        Assert.IsAssignableFrom<ISecureChannelProvider>(provider);

        var channel = (ISecureChannelProvider)provider;
        HandshakeRequest req = channel.BuildHandshakeRequest(TestVendorSecret, out byte[] pubXY, out byte[] salt);

        Assert.Equal(SecureWireConstants.ProtocolVersionV2, req.ProtocolVersion);
        Assert.Equal(64, pubXY.Length);
        Assert.Equal(16, salt.Length);
    }

    [Fact]
    public async Task CreateBestAvailable_FullHandshakeAndEncryptedReadWrite_InteroperatesWithMcuSecurityModule()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        ISecureChannelProvider provider = NativeSecureChannelProvider.CreateBestAvailable(nativeFlags: 1);
        using var session = new SecureTunnelSession(provider, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) => server.ProcessFrameAsync(tx, ct),
            session);

        await client.ConnectAsync();
        Assert.True(client.IsConnected);

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 2);
        ushort[] read = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.Equal(new ushort[] { 2 }, read);

        if (NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            Assert.IsType<NativeSecureChannelProvider>(provider);
        }
        else
        {
            Assert.IsType<ManagedSecureCryptoEngine>(provider);
        }
    }

    [Fact]
    public void VerifyAppIntegrity_WithAllowDebuggerFlag_ReturnsTrueWhenNativeDllPresent()
    {
        bool expected = NativeSecureChannelProvider.IsNativeLibraryAvailable();
        Assert.Equal(expected, NativeSecureChannelProvider.VerifyAppIntegrity(allowDebugger: true));
    }

    [Fact]
    public void NativeProvider_WithEmbeddedSecrets_BuildsValidHandshakeRequest()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        using var native = new NativeSecureChannelProvider(flags: 1);
        HandshakeRequest req = native.BuildHandshakeRequest(ReadOnlySpan<byte>.Empty, out byte[] pubXY, out byte[] salt);
        Assert.Equal(SecureWireConstants.ProtocolVersionV2, req.ProtocolVersion);
        Assert.Equal(64, pubXY.Length);
        Assert.Equal(16, salt.Length);
        Assert.Equal(8, req.VendorToken.Length);
    }
}
