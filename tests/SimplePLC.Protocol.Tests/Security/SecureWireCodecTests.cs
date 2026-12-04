using SimplePLC.Protocol.Security;

namespace SimplePLC.Protocol.Tests.Security;

public sealed class SecureWireCodecTests
{
    [Fact]
    public void EncodeDecodeDeviceCertificate_Valid144Bytes_RoundtripsExactly()
    {
        byte[] uid = { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C };
        byte[] pubKey = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
        byte[] caSig = Enumerable.Range(100, 64).Select(i => (byte)i).ToArray();
        var cert = new DeviceCertificate(uid, 0x0201, 0x000F, pubKey, caSig);

        Span<byte> buffer = stackalloc byte[SecureWireConstants.DeviceCertSize];
        SecureWireCodec.EncodeDeviceCertificate(cert, buffer);

        Assert.Equal(0x01, buffer[12]); // Little-Endian low byte of 0x0201
        Assert.Equal(0x02, buffer[13]); // Little-Endian high byte of 0x0201

        DeviceCertificate decoded = SecureWireCodec.DecodeDeviceCertificate(buffer);
        Assert.Equal(uid, decoded.Uid96Bit);
        Assert.Equal((ushort)0x0201, decoded.HwRevision);
        Assert.Equal((ushort)0x000F, decoded.CertFlags);
        Assert.Equal(pubKey, decoded.DevicePublicKeyXY);
        Assert.Equal(caSig, decoded.FactoryCaSignatureRS);
    }

    [Fact]
    public void EncodeDecodeHandshakeRequest_Valid92Bytes_RoundtripsExactly()
    {
        byte[] pubKey = Enumerable.Range(0, 64).Select(i => (byte)(i + 1)).ToArray();
        byte[] salt = Enumerable.Range(0, 16).Select(i => (byte)(i + 0xA0)).ToArray();
        byte[] token = { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 };
        var req = new HandshakeRequest(SecureWireConstants.ProtocolVersionV2, pubKey, salt, token);

        Span<byte> buffer = stackalloc byte[SecureWireConstants.HandshakeReqSize];
        SecureWireCodec.EncodeHandshakeRequest(req, buffer);

        Assert.Equal(0x53, buffer[0]); // 'S'
        Assert.Equal(0x48, buffer[1]); // 'H'
        Assert.Equal(0x02, buffer[2]);

        HandshakeRequest decoded = SecureWireCodec.DecodeHandshakeRequest(buffer);
        Assert.Equal(SecureWireConstants.ProtocolVersionV2, decoded.ProtocolVersion);
        Assert.Equal(pubKey, decoded.AppPublicKeyXY);
        Assert.Equal(salt, decoded.AppSalt);
        Assert.Equal(token, decoded.VendorToken);
    }

    [Fact]
    public void EncodeDecodeHandshakeResponse_Valid148Bytes_RoundtripsExactly()
    {
        byte[] pubKey = Enumerable.Range(0, 64).Select(i => (byte)(i + 0x10)).ToArray();
        byte[] salt = Enumerable.Range(0, 16).Select(i => (byte)(i + 0xB0)).ToArray();
        byte[] sig = Enumerable.Range(0, 64).Select(i => (byte)(i + 0x50)).ToArray();
        var resp = new HandshakeResponse(SecureStatusCode.PasswordRequired, 0x20, pubKey, salt, sig);

        Span<byte> buffer = stackalloc byte[SecureWireConstants.HandshakeRespSize];
        SecureWireCodec.EncodeHandshakeResponse(resp, buffer);

        Assert.Equal(0x53, buffer[0]); // 'S'
        Assert.Equal(0x53, buffer[1]); // 'S'

        HandshakeResponse decoded = SecureWireCodec.DecodeHandshakeResponse(buffer);
        Assert.Equal(SecureStatusCode.PasswordRequired, decoded.StatusCode);
        Assert.Equal((byte)0x20, decoded.McuHwRevision);
        Assert.Equal(pubKey, decoded.McuPublicKeyXY);
        Assert.Equal(salt, decoded.McuSalt);
        Assert.Equal(sig, decoded.McuChallengeSignatureRS);
    }

    [Fact]
    public void WrapAndUnwrapModbusFc64RtuFrame_Within256ByteLimit_Succeeds()
    {
        byte[] payload = new byte[SecureWireConstants.HandshakeRespSize]; // 148 + 5 = 153B <= 256B
        payload[0] = 0x53;
        payload[^1] = 0xAA;

        byte[] frame = SecureWireCodec.WrapModbusFc64RtuFrame(1, SecureWireConstants.SubFcHandshakeResp, payload);
        Assert.Equal(153, frame.Length);

        bool ok = SecureWireCodec.TryUnwrapModbusFc64RtuFrame(frame, out byte slaveId, out byte subFc, out ReadOnlySpan<byte> unwrapped);
        Assert.True(ok);
        Assert.Equal((byte)1, slaveId);
        Assert.Equal(SecureWireConstants.SubFcHandshakeResp, subFc);
        Assert.True(unwrapped.SequenceEqual(payload));
    }

    [Fact]
    public void WrapModbusFc64RtuFrame_Exceeding256Bytes_ThrowsArgumentException()
    {
        byte[] oversized = new byte[252]; // 252 + 5 = 257B > 256B
        Assert.Throws<ArgumentException>(() =>
            SecureWireCodec.WrapModbusFc64RtuFrame(1, SecureWireConstants.SubFcSecureData, oversized, enforceRtuAduLimit: true));
    }

    [Fact]
    public void TryUnwrapModbusFc64RtuFrame_CorruptedCrc_ReturnsFalse()
    {
        byte[] frame = SecureWireCodec.WrapModbusFc64RtuFrame(1, SecureWireConstants.SubFcGetCert, new byte[] { 0x02, 0x00 });
        frame[^1] ^= 0x01; // Flip 1 bit in CRC

        bool ok = SecureWireCodec.TryUnwrapModbusFc64RtuFrame(frame.AsSpan(), out _, out _, out _);
        Assert.False(ok);
    }
}
