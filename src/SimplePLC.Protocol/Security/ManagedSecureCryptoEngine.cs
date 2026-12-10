using System.Buffers.Binary;
using System.Security.Cryptography;

namespace SimplePLC.Protocol.Security;

/// <summary>
/// Bộ thực thi mật mã tham chiếu thuần .NET 8 cho chuẩn <c>SPLC-SPEC-SECURITY-001</c> v2.0:
/// ECDH P-256, ECDSA P-256 (IEEE P1363), HKDF-SHA256, HMAC-SHA256 và ChaCha20-Poly1305 AEAD.
/// </summary>
public sealed class ManagedSecureCryptoEngine : ISecureChannelProvider, IDisposable
{
    private ECDiffieHellman? _ephemeralEcdh;
    private bool _disposed;

    /// <inheritdoc />
    public HandshakeRequest BuildHandshakeRequest(
        ReadOnlySpan<byte> vendorSecret,
        out byte[] appPublicKeyXY,
        out byte[] appSalt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _ephemeralEcdh?.Dispose();
        _ephemeralEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

        ECParameters ecParams = _ephemeralEcdh.ExportParameters(false);
        appPublicKeyXY = ExportPublicKeyXY(ecParams);

        appSalt = new byte[SecureWireConstants.SaltSize];
        RandomNumberGenerator.Fill(appSalt);

        byte[] vendorToken = ComputeVendorToken(appSalt, appPublicKeyXY, vendorSecret);

        return new HandshakeRequest(
            SecureWireConstants.ProtocolVersionV2,
            appPublicKeyXY,
            appSalt,
            vendorToken);
    }

    /// <inheritdoc />
    public bool VerifyCertAndCompleteHandshake(
        ReadOnlySpan<byte> rootCaPublicKeyXY,
        DeviceCertificate certificate,
        HandshakeResponse response,
        ReadOnlySpan<byte> appSalt,
        ReadOnlySpan<byte> appPublicKeyXY,
        out byte[] txKey,
        out byte[] rxKey,
        out uint sessionId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        txKey = Array.Empty<byte>();
        rxKey = Array.Empty<byte>();
        sessionId = 0;

        if (_ephemeralEcdh is null)
        {
            return false;
        }

        // 1. Xác minh chữ ký Factory Root CA trên DeviceCertificate (bytes[0..79])
        if (!VerifyDeviceCertificate(rootCaPublicKeyXY, certificate))
        {
            return false;
        }

        // 2. Xác minh chữ ký Challenge (162B gồm status_code và protocol_version = 0x02, không dùng McuHwRevision) bằng DevicePublicKeyXY trong chứng chỉ
        byte[] challengeDigestInput = BuildChallengeInput(
            appSalt,
            response.McuSalt,
            response.McuPublicKeyXY,
            appPublicKeyXY,
            (byte)response.StatusCode,
            SecureWireConstants.ProtocolVersionV2);

        if (!VerifySignatureP256(certificate.DevicePublicKeyXY, challengeDigestInput, response.McuChallengeSignatureRS))
        {
            return false;
        }

        // 3. Tính Shared Secret bằng Ephemeral ECDH P-256 và dẫn xuất 2 khóa 2 chiều bằng HKDF-SHA256
        byte[] sharedSecret = DeriveEcdhSharedSecret(_ephemeralEcdh, response.McuPublicKeyXY);
        try
        {
            DeriveSessionKeys(sharedSecret, appSalt, response.McuSalt, out txKey, out rxKey, out sessionId);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
            _ephemeralEcdh.Dispose();
            _ephemeralEcdh = null;
        }
    }

    /// <inheritdoc />
    public byte[] EncryptFrame(
        ReadOnlySpan<byte> sessionKey,
        uint sessionId,
        ulong packetCounter,
        ReadOnlySpan<byte> plaintext)
    {
        if (sessionKey.Length != SecureWireConstants.SessionKeySize)
        {
            throw new ArgumentException("SessionKey must be 32 bytes.", nameof(sessionKey));
        }

        if (plaintext.Length == 0 || plaintext.Length > SecureWireConstants.MaxPayloadSize)
        {
            throw new ArgumentOutOfRangeException(nameof(plaintext), $"Plaintext must be 1..{SecureWireConstants.MaxPayloadSize} bytes.");
        }

        int totalSize = SecureWireConstants.SecureHeaderSize + plaintext.Length + SecureWireConstants.AuthTagSize;
        var output = new byte[totalSize];

        var header = new SecureFrameHeader((ushort)plaintext.Length, sessionId, packetCounter);
        Span<byte> headerSpan = output.AsSpan(0, SecureWireConstants.SecureHeaderSize);
        SecureWireCodec.EncodeSecureHeader(header, headerSpan);

        Span<byte> nonce = stackalloc byte[SecureWireConstants.NonceSize];
        BuildNonce(sessionId, packetCounter, nonce);

        Span<byte> ciphertext = output.AsSpan(SecureWireConstants.SecureHeaderSize, plaintext.Length);
        Span<byte> tag = output.AsSpan(SecureWireConstants.SecureHeaderSize + plaintext.Length, SecureWireConstants.AuthTagSize);

        ChaCha20Poly1305Rfc8439.Encrypt(sessionKey, nonce, plaintext, ciphertext, tag, headerSpan);

        return output;
    }

    /// <inheritdoc />
    public bool TryDecryptFrame(
        ReadOnlySpan<byte> sessionKey,
        uint expectedSessionId,
        ulong expectedMinCounter,
        ReadOnlySpan<byte> frame,
        out ulong receivedCounter,
        out byte[] plaintext)
    {
        receivedCounter = 0;
        plaintext = Array.Empty<byte>();

        if (sessionKey.Length != SecureWireConstants.SessionKeySize ||
            frame.Length < SecureWireConstants.SecureHeaderSize + 1 + SecureWireConstants.AuthTagSize)
        {
            return false;
        }

        SecureFrameHeader header;
        try
        {
            header = SecureWireCodec.DecodeSecureHeader(frame[..SecureWireConstants.SecureHeaderSize]);
        }
        catch (InvalidDataException)
        {
            return false;
        }

        int expectedFrameLen = SecureWireConstants.SecureHeaderSize + header.PayloadLength + SecureWireConstants.AuthTagSize;
        if (header.PayloadLength == 0 ||
            header.PayloadLength > SecureWireConstants.MaxPayloadSize ||
            frame.Length != expectedFrameLen)
        {
            return false;
        }

        if (header.SessionId != expectedSessionId || header.PacketCounter < expectedMinCounter)
        {
            return false;
        }

        ReadOnlySpan<byte> headerSpan = frame[..SecureWireConstants.SecureHeaderSize];
        ReadOnlySpan<byte> ciphertext = frame.Slice(SecureWireConstants.SecureHeaderSize, header.PayloadLength);
        ReadOnlySpan<byte> tag = frame.Slice(SecureWireConstants.SecureHeaderSize + header.PayloadLength, SecureWireConstants.AuthTagSize);

        Span<byte> nonce = stackalloc byte[SecureWireConstants.NonceSize];
        BuildNonce(header.SessionId, header.PacketCounter, nonce);

        var buffer = new byte[header.PayloadLength];
        if (!ChaCha20Poly1305Rfc8439.TryDecrypt(sessionKey, nonce, ciphertext, tag, buffer, headerSpan))
        {
            CryptographicOperations.ZeroMemory(buffer);
            return false;
        }

        receivedCounter = header.PacketCounter;
        plaintext = buffer;
        return true;
    }

    /// <summary>
    /// Tính <c>vendor_token</c> 8 bytes bằng HMAC-SHA256(<c>app_salt || app_pubkey_xy</c>, <c>vendorSecret</c>).
    /// </summary>
    public static byte[] ComputeVendorToken(
        ReadOnlySpan<byte> appSalt,
        ReadOnlySpan<byte> appPublicKeyXY,
        ReadOnlySpan<byte> vendorSecret)
    {
        Span<byte> msg = stackalloc byte[SecureWireConstants.SaltSize + SecureWireConstants.PubKeyXYSize];
        appSalt.CopyTo(msg[..SecureWireConstants.SaltSize]);
        appPublicKeyXY.CopyTo(msg[SecureWireConstants.SaltSize..]);

        Span<byte> fullMac = stackalloc byte[32];
        HMACSHA256.HashData(vendorSecret, msg, fullMac);
        return fullMac[..SecureWireConstants.VendorTokenSize].ToArray();
    }

    /// <summary>
    /// Dẫn xuất <c>K_app_to_mcu (32B)</c>, <c>K_mcu_to_app (32B)</c> và <c>SessionId (4B)</c> theo HKDF-SHA256 (RFC 5869, 68 bytes OKM).
    /// </summary>
    public static void DeriveSessionKeys(
        ReadOnlySpan<byte> sharedSecret,
        ReadOnlySpan<byte> appSalt,
        ReadOnlySpan<byte> mcuSalt,
        out byte[] appToMcuKey,
        out byte[] mcuToAppKey,
        out uint sessionId)
    {
        Span<byte> salt = stackalloc byte[SecureWireConstants.SaltSize * 2];
        appSalt.CopyTo(salt[..SecureWireConstants.SaltSize]);
        mcuSalt.CopyTo(salt[SecureWireConstants.SaltSize..]);

        Span<byte> okm = stackalloc byte[SecureWireConstants.SessionKeySize * 2 + 4];
        HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            okm,
            salt,
            SecureWireConstants.HkdfInfo);

        appToMcuKey = okm[..SecureWireConstants.SessionKeySize].ToArray();
        mcuToAppKey = okm.Slice(SecureWireConstants.SessionKeySize, SecureWireConstants.SessionKeySize).ToArray();
        sessionId = BinaryPrimitives.ReadUInt32LittleEndian(okm[(SecureWireConstants.SessionKeySize * 2)..]);
        CryptographicOperations.ZeroMemory(okm);
    }

    /// <summary>
    /// Tạo dữ liệu đầu vào 162 bytes cho chữ ký Challenge ECDSA:
    /// <c>app_salt(16) || mcu_salt(16) || mcu_pubkey_xy(64) || app_pubkey_xy(64) || status_code(1) || version(1)</c>.
    /// </summary>
    public static byte[] BuildChallengeInput(
        ReadOnlySpan<byte> appSalt,
        ReadOnlySpan<byte> mcuSalt,
        ReadOnlySpan<byte> mcuPublicKeyXY,
        ReadOnlySpan<byte> appPublicKeyXY,
        byte statusCode,
        byte version)
    {
        var data = new byte[SecureWireConstants.SaltSize * 2 + SecureWireConstants.PubKeyXYSize * 2 + 2];
        appSalt.CopyTo(data.AsSpan(0, 16));
        mcuSalt.CopyTo(data.AsSpan(16, 16));
        mcuPublicKeyXY.CopyTo(data.AsSpan(32, 64));
        appPublicKeyXY.CopyTo(data.AsSpan(96, 64));
        data[160] = statusCode;
        data[161] = version;
        return data;
    }

    /// <summary>
    /// Xác minh chữ ký Factory Root CA trên 80 bytes đầu của <see cref="DeviceCertificate"/>.
    /// </summary>
    public static bool VerifyDeviceCertificate(ReadOnlySpan<byte> rootCaPublicKeyXY, DeviceCertificate certificate)
    {
        Span<byte> certBytes = stackalloc byte[SecureWireConstants.DeviceCertSize];
        SecureWireCodec.EncodeDeviceCertificate(certificate, certBytes);
        return VerifySignatureP256(rootCaPublicKeyXY, certBytes[..80], certificate.FactoryCaSignatureRS);
    }

    /// <summary>
    /// Ký dữ liệu bằng khóa bí mật ECDSA P-256 (xuất chữ ký 64 bytes định dạng IEEE P1363 <c>r || s</c>).
    /// </summary>
    public static byte[] SignDataP256(ReadOnlySpan<byte> privateKeyD, ReadOnlySpan<byte> publicKeyXY, ReadOnlySpan<byte> data)
    {
        ECParameters ecParams = BuildEcParameters(publicKeyXY, privateKeyD);
        using var ecdsa = ECDsa.Create(ecParams);
        return ecdsa.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>
    /// Xác minh chữ ký ECDSA P-256 (64 bytes <c>r || s</c>) bằng khóa công khai <c>X || Y</c>.
    /// </summary>
    public static bool VerifySignatureP256(
        ReadOnlySpan<byte> publicKeyXY,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> signatureRS)
    {
        if (publicKeyXY.Length != SecureWireConstants.PubKeyXYSize ||
            signatureRS.Length != SecureWireConstants.SignatureRSSize)
        {
            return false;
        }

        try
        {
            ECParameters ecParams = BuildEcParameters(publicKeyXY, ReadOnlySpan<byte>.Empty);
            using var ecdsa = ECDsa.Create(ecParams);
            return ecdsa.VerifyData(data, signatureRS, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// Tính Shared Secret 32 bytes từ khóa riêng ECDH P-256 cục bộ và khóa công khai đối phương.
    /// </summary>
    public static byte[] DeriveEcdhSharedSecret(ECDiffieHellman localEcdh, ReadOnlySpan<byte> peerPublicKeyXY)
    {
        ECParameters peerParams = BuildEcParameters(peerPublicKeyXY, ReadOnlySpan<byte>.Empty);
        using var peerEcdh = ECDiffieHellman.Create(peerParams);
        return localEcdh.DeriveRawSecretAgreement(peerEcdh.PublicKey);
    }

    /// <summary>
    /// Trích xuất khóa công khai <c>X || Y</c> (64 bytes Big-Endian) từ <see cref="ECParameters"/>.
    /// </summary>
    public static byte[] ExportPublicKeyXY(ECParameters ecParams)
    {
        var xy = new byte[SecureWireConstants.PubKeyXYSize];
        ecParams.Q.X!.CopyTo(xy, 0);
        ecParams.Q.Y!.CopyTo(xy, SecureWireConstants.PubKeyCoordSize);
        return xy;
    }

    private static ECParameters BuildEcParameters(ReadOnlySpan<byte> publicKeyXY, ReadOnlySpan<byte> privateKeyD)
    {
        var ecParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = publicKeyXY[..SecureWireConstants.PubKeyCoordSize].ToArray(),
                Y = publicKeyXY[SecureWireConstants.PubKeyCoordSize..SecureWireConstants.PubKeyXYSize].ToArray()
            }
        };

        if (!privateKeyD.IsEmpty)
        {
            ecParams.D = privateKeyD.ToArray();
        }

        return ecParams;
    }

    private static void BuildNonce(uint sessionId, ulong packetCounter, Span<byte> nonce12)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(nonce12[..4], sessionId);
        BinaryPrimitives.WriteUInt64LittleEndian(nonce12[4..12], packetCounter);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _ephemeralEcdh?.Dispose();
        _ephemeralEcdh = null;
        _disposed = true;
    }
}
