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

    [Fact]
    public void WrapModbusFc64TcpFrame_AndTryUnwrap_RoundTripsMbapCorrectly()
    {
        byte[] payload = { 0x02, 0x00 };
        byte[] mbapFrame = SecureWireCodec.WrapModbusFc64TcpFrame(0x1234, 1, SecureWireConstants.SubFcGetCert, payload);

        Assert.Equal(11, mbapFrame.Length); // 9 + 2
        bool ok = SecureWireCodec.TryUnwrapModbusFc64TcpFrame(
            mbapFrame.AsMemory(),
            out ushort txId,
            out byte unitId,
            out byte subFc,
            out ReadOnlyMemory<byte> unwrapped);

        Assert.True(ok);
        Assert.Equal(0x1234, txId);
        Assert.Equal(1, unitId);
        Assert.Equal(SecureWireConstants.SubFcGetCert, subFc);
        Assert.Equal(payload, unwrapped.ToArray());
    }

    [Fact]
    public void TryUnwrapModbusFc64TcpFrame_InvalidProtoIdOrTruncated_ReturnsFalse()
    {
        byte[] mbapFrame = SecureWireCodec.WrapModbusFc64TcpFrame(0x0001, 1, SecureWireConstants.SubFcGetCert, new byte[] { 0x02, 0x00 });
        mbapFrame[2] = 0x01; // Corrupt Protocol ID

        Assert.False(SecureWireCodec.TryUnwrapModbusFc64TcpFrame(mbapFrame.AsSpan(), out _, out _, out _, out _));
        Assert.False(SecureWireCodec.TryUnwrapModbusFc64TcpFrame(mbapFrame.AsSpan(0, 8), out _, out _, out _, out _));
    }

    [Fact]
    public void SecureStatusCode_NotSupported_Is0x06()
    {
        Assert.Equal((byte)0x06, (byte)SecureStatusCode.NotSupported);
    }

    [Fact]
    public void WrapModbusFc64TcpFrame_Exceeding260Bytes_ThrowsArgumentException()
    {
        // 252B payload + 9B (MBAP 7 + FC 1 + SubFC 1) = 261B > 260B
        byte[] oversizedPayload = new byte[252];

        Assert.Throws<ArgumentException>(() =>
            SecureWireCodec.WrapModbusFc64TcpFrame(1, 1, SecureWireConstants.SubFcSecureData, oversizedPayload));
    }

    [Fact]
    public void WrapModbusFc64TcpFrame_At257Bytes_Succeeds()
    {
        // Lựa chọn A: 16B Header + 216B Ciphertext + 16B Tag = 248B payload -> 257B <= 260B
        byte[] maxOptionAPayload = new byte[248];
        maxOptionAPayload[0] = 0xAB;
        maxOptionAPayload[^1] = 0xCD;

        byte[] frame = SecureWireCodec.WrapModbusFc64TcpFrame(0x1234, 1, SecureWireConstants.SubFcSecureData, maxOptionAPayload);

        Assert.Equal(257, frame.Length);
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64TcpFrame(frame.AsSpan(), out ushort txId, out byte unitId, out byte subFunc, out ReadOnlySpan<byte> unwrapped));
        Assert.Equal((ushort)0x1234, txId);
        Assert.Equal((byte)1, unitId);
        Assert.Equal(SecureWireConstants.SubFcSecureData, subFunc);
        Assert.Equal(maxOptionAPayload, unwrapped.ToArray());
    }

    [Fact]
    public void DecodeHandshakeRequest_BadSof_ThrowsInvalidDataException()
    {
        byte[] buffer = new byte[SecureWireConstants.HandshakeReqSize];
        buffer[0] = 0xFF;
        buffer[1] = 0xFF;

        Assert.Throws<InvalidDataException>(() => SecureWireCodec.DecodeHandshakeRequest(buffer));
    }

    [Fact]
    public void DecodeHandshakeResponse_BadSof_ThrowsInvalidDataException()
    {
        byte[] buffer = new byte[SecureWireConstants.HandshakeRespSize];
        buffer[0] = 0x00;
        buffer[1] = 0x00;

        Assert.Throws<InvalidDataException>(() => SecureWireCodec.DecodeHandshakeResponse(buffer));
    }

    [Fact]
    public void DecodeSecureHeader_BadSof_ThrowsInvalidDataException()
    {
        byte[] buffer = new byte[SecureWireConstants.SecureHeaderSize];
        buffer[0] = 0x12;
        buffer[1] = 0x34;

        Assert.Throws<InvalidDataException>(() => SecureWireCodec.DecodeSecureHeader(buffer));
    }

    [Fact]
    public void DecodeCodecMethods_InvalidBufferLength_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            SecureWireCodec.DecodeDeviceCertificate(new byte[SecureWireConstants.DeviceCertSize - 1]));
        Assert.Throws<ArgumentException>(() =>
            SecureWireCodec.DecodeHandshakeRequest(new byte[SecureWireConstants.HandshakeReqSize - 1]));
        Assert.Throws<ArgumentException>(() =>
            SecureWireCodec.DecodeHandshakeResponse(new byte[SecureWireConstants.HandshakeRespSize + 1]));
        Assert.Throws<ArgumentException>(() =>
            SecureWireCodec.DecodeSecureHeader(new byte[SecureWireConstants.SecureHeaderSize - 1]));
    }

    [Fact]
    public void EncryptFrame_EmptyOrOversizedPlaintext_ThrowsArgumentOutOfRangeException()
    {
        using var crypto = new ManagedSecureCryptoEngine();
        byte[] key = Enumerable.Range(0, SecureWireConstants.SessionKeySize).Select(i => (byte)i).ToArray();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            crypto.EncryptFrame(key, sessionId: 1, packetCounter: 0, ReadOnlySpan<byte>.Empty));

        byte[] oversized = new byte[SecureWireConstants.MaxPayloadSize + 1];
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            crypto.EncryptFrame(key, sessionId: 1, packetCounter: 0, oversized));
    }

    [Fact]
    public void TryDecryptFrame_WrongSessionIdOrPacketCounter_ReturnsFalse()
    {
        using var crypto = new ManagedSecureCryptoEngine();
        byte[] key = Enumerable.Range(0, SecureWireConstants.SessionKeySize).Select(i => (byte)i).ToArray();
        byte[] plaintext = { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 };

        byte[] encrypted = crypto.EncryptFrame(key, sessionId: 0x11223344, packetCounter: 5, plaintext);

        Assert.False(crypto.TryDecryptFrame(key, expectedSessionId: 0x99887766, expectedMinCounter: 5, encrypted, out _, out _));
        Assert.False(crypto.TryDecryptFrame(key, expectedSessionId: 0x11223344, expectedMinCounter: 6, encrypted, out _, out _));
    }
}
