using System.Buffers.Binary;
using System.Security.Cryptography;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Tests.Security;

/// <summary>
/// Kiểm thử đối chứng độc lập (Golden Wire Transcript) mô phỏng chính xác định dạng khung dây
/// của firmware STM32H523 và script Python <c>splc_app_sim.py</c> nhằm chống lỗi tự khớp giả lập (Self-Mocking).
/// </summary>
public sealed class GoldenWireTranscriptTests
{
    private static readonly byte[] IndependentVendorSecret =
        Enumerable.Range(0x31, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public void GetCertWireFrame_RtuAndTcp_MatchesExactZeroByteIcdContract()
    {
        byte[] rtuFrame = RtuSecureWireFramer.Instance.Wrap(1, SecureWireConstants.SubFcGetCert, ReadOnlySpan<byte>.Empty);
        Assert.Equal(5, rtuFrame.Length);
        Assert.Equal((byte)0x01, rtuFrame[0]);
        Assert.Equal(SecureWireConstants.ModbusFunctionSecure, rtuFrame[1]);
        Assert.Equal(SecureWireConstants.SubFcGetCert, rtuFrame[2]);
        ushort expectedCrc = Crc16Modbus.Compute(rtuFrame.AsSpan(0, 3));
        Assert.Equal(expectedCrc, BinaryPrimitives.ReadUInt16LittleEndian(rtuFrame.AsSpan(3, 2)));

        var tcpFramer = new TcpMbapSecureWireFramer();
        byte[] tcpFrame = tcpFramer.Wrap(1, SecureWireConstants.SubFcGetCert, ReadOnlySpan<byte>.Empty);
        Assert.Equal(9, tcpFrame.Length);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x03, 0x01, 0x64, 0x04 }, tcpFrame[2..9]);
    }

    [Theory]
    [InlineData((byte)0x00)] // Real STM32H523 board (wifi-io)
    [InlineData((byte)0x07)] // Independent Python simulator MockLink
    [InlineData((byte)0xFF)] // Adversarial arbitrary hardware revision byte
    public void HandshakeTranscript_IndependentMcuSignsWithProtoV2_VerifiedDespiteArbitraryHwRevision(byte mcuHwRevision)
    {
        byte[] rootPriv = RandomNumberGenerator.GetBytes(32);
        byte[] rootPub = DerivePublicKeyXY(rootPriv);
        byte[] devPriv = RandomNumberGenerator.GetBytes(32);
        byte[] devPub = DerivePublicKeyXY(devPriv);
        byte[] uid = { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80, 0x90, 0xA0, 0xB0, 0xC0 };

        byte[] certBody80 = new byte[80];
        uid.CopyTo(certBody80, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(certBody80.AsSpan(12, 2), 0x0200); // hw_revision = 512
        BinaryPrimitives.WriteUInt16LittleEndian(certBody80.AsSpan(14, 2), 0x0101);
        devPub.CopyTo(certBody80, 16);
        byte[] caSig = ManagedSecureCryptoEngine.SignDataP256(rootPriv, rootPub, certBody80);
        var cert = new DeviceCertificate(uid, 0x0200, 0x0101, devPub, caSig);

        // 1. Managed C# Engine
        using var managed = new ManagedSecureCryptoEngine();
        HandshakeRequest req = managed.BuildHandshakeRequest(IndependentVendorSecret, out byte[] appPub, out byte[] appSalt);
        Assert.True(VerifyIndependentHandshake(
            managed, rootPub, cert, devPriv, devPub, mcuHwRevision, req, appPub, appSalt));

        // 2. Native C++20 DLL
        if (NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            using var native = new NativeSecureChannelProvider(flags: 1);
            HandshakeRequest natReq = native.BuildHandshakeRequest(IndependentVendorSecret, out byte[] natAppPub, out byte[] natSalt);
            Assert.True(VerifyIndependentHandshake(
                native, rootPub, cert, devPriv, devPub, mcuHwRevision, natReq, natAppPub, natSalt));
        }
    }

    private static bool VerifyIndependentHandshake(
        ISecureChannelProvider provider,
        byte[] rootPub,
        DeviceCertificate cert,
        byte[] devPriv,
        byte[] devPub,
        byte mcuHwRevision,
        HandshakeRequest req,
        byte[] appPub,
        byte[] appSalt)
    {
        // Verify vendor_token exactly as firmware / splc_app_sim.py does: HMAC(secret, app_salt || app_pub)[0..7]
        byte[] macInput = new byte[80];
        appSalt.CopyTo(macInput, 0);
        appPub.CopyTo(macInput, 16);
        byte[] expectedToken = HMACSHA256.HashData(IndependentVendorSecret, macInput)[..8];
        Assert.Equal(expectedToken, req.VendorToken);

        // Build independent MCU response: mcu_hw_revision != 0x02, signature uses protocol_version = 0x02
        using var mcuEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] mcuPub = ManagedSecureCryptoEngine.ExportPublicKeyXY(mcuEcdh.ExportParameters(false));
        byte[] mcuSalt = RandomNumberGenerator.GetBytes(16);

        byte[] challenge162 = new byte[162];
        appSalt.CopyTo(challenge162, 0);
        mcuSalt.CopyTo(challenge162, 16);
        mcuPub.CopyTo(challenge162, 32);
        appPub.CopyTo(challenge162, 96);
        challenge162[160] = (byte)SecureStatusCode.Ok;
        challenge162[161] = SecureWireConstants.ProtocolVersionV2; // 0x02

        byte[] sig = ManagedSecureCryptoEngine.SignDataP256(devPriv, devPub, challenge162);
        var resp = new HandshakeResponse(SecureStatusCode.Ok, mcuHwRevision, mcuPub, mcuSalt, sig);

        return provider.VerifyCertAndCompleteHandshake(
            rootPub, cert, resp, appSalt, appPub, out _, out _, out _);
    }

    private static byte[] DerivePublicKeyXY(byte[] privD)
    {
        using var ecdsa = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = privD
        });
        return ManagedSecureCryptoEngine.ExportPublicKeyXY(ecdsa.ExportParameters(false));
    }
}
