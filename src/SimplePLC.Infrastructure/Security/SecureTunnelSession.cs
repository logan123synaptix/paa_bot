using System.Security.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Quản lý vòng đời phiên Secure Tunnel phía SynaptiX IDE:
/// lưu cache chứng chỉ thiết bị, bắt tay 2 bước, theo dõi bộ đếm gói tin và tự động Re-key.
/// </summary>
public sealed class SecureTunnelSession : IDisposable
{
    private readonly ISecureChannelProvider _crypto;
    private readonly byte[] _rootCaPublicKeyXY;
    private readonly byte[] _vendorSecret;

    private DeviceCertificate? _cachedCert;
    private byte[]? _sessionKey;
    private uint _sessionId;
    private ulong _txCounter;
    private ulong _expectedRxCounter;
    private bool _disposed;

    /// <summary>
    /// Ngưỡng số gói tin gửi đi trước khi tự động Re-keying (mặc định <c>ulong.MaxValue - 1</c>).
    /// </summary>
    public ulong RekeyThreshold { get; set; } = ulong.MaxValue - 1;

    /// <summary>
    /// Trạng thái phiên đã thiết lập khóa mã hóa hay chưa.
    /// </summary>
    public bool IsEstablished => _sessionKey is not null;

    /// <summary>
    /// Thiết bị có yêu cầu mở khóa bằng mật khẩu PLC hay không.
    /// </summary>
    public bool IsPasswordRequired { get; private set; }

    /// <summary>
    /// Chứng chỉ thiết bị đã xác thực qua Factory Root CA.
    /// </summary>
    public DeviceCertificate? VerifiedCertificate => _cachedCert;

    /// <summary>
    /// ID phiên hiện tại (phục vụ kiểm tra Re-keying trong test).
    /// </summary>
    public uint CurrentSessionId => _sessionId;

    /// <summary>
    /// Khởi tạo <see cref="SecureTunnelSession"/>.
    /// </summary>
    public SecureTunnelSession(
        ISecureChannelProvider crypto,
        byte[] rootCaPublicKeyXY,
        byte[] vendorSecret)
    {
        ArgumentNullException.ThrowIfNull(crypto);
        _crypto = crypto;
        _rootCaPublicKeyXY = (byte[])rootCaPublicKeyXY.Clone();
        _vendorSecret = (byte[])vendorSecret.Clone();
    }

    /// <summary>
    /// Thực hiện bắt tay 2 bước (<c>SubFC 0x04</c> nếu chưa cache Cert + <c>SubFC 0x01/0x02</c>) với MCU.
    /// </summary>
    public async Task EstablishAsync(
        byte slaveId,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> transport,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Bước 1: Lấy và xác minh DeviceCertificate nếu chưa cache
        if (_cachedCert is null)
        {
            byte[] getCertReq = SecureWireCodec.WrapModbusFc64RtuFrame(
                slaveId,
                SecureWireConstants.SubFcGetCert,
                new byte[] { SecureWireConstants.ProtocolVersionV2, 0x00 });

            byte[] certRespFrame = await transport(getCertReq, ct).ConfigureAwait(false);
            if (!SecureWireCodec.TryUnwrapModbusFc64RtuFrame(certRespFrame.AsMemory(), out _, out byte subFc, out ReadOnlyMemory<byte> certBytes) ||
                subFc != SecureWireConstants.SubFcGetCert ||
                certBytes.Length != SecureWireConstants.DeviceCertSize)
            {
                throw new InvalidOperationException("Failed to retrieve DeviceCertificate from MCU.");
            }

            _cachedCert = SecureWireCodec.DecodeDeviceCertificate(certBytes.Span);
        }

        // Bước 2: Bắt tay Ephemeral ECDH + Xác minh chữ ký Challenge
        HandshakeRequest req = _crypto.BuildHandshakeRequest(_vendorSecret, out byte[] appPubXY, out byte[] appSalt);
        byte[] reqBytes = new byte[SecureWireConstants.HandshakeReqSize];
        SecureWireCodec.EncodeHandshakeRequest(req, reqBytes);

        byte[] wrappedReq = SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, SecureWireConstants.SubFcHandshakeReq, reqBytes);
        byte[] wrappedResp = await transport(wrappedReq, ct).ConfigureAwait(false);

        if (!SecureWireCodec.TryUnwrapModbusFc64RtuFrame(wrappedResp.AsMemory(), out _, out byte respSubFc, out ReadOnlyMemory<byte> respBytes) ||
            respSubFc != SecureWireConstants.SubFcHandshakeResp ||
            respBytes.Length != SecureWireConstants.HandshakeRespSize)
        {
            throw new CryptographicException("MCU did not return a valid HandshakeResponse (Silent Drop or Lockout).");
        }

        HandshakeResponse resp = SecureWireCodec.DecodeHandshakeResponse(respBytes.Span);
        if (resp.StatusCode != SecureStatusCode.Ok && resp.StatusCode != SecureStatusCode.PasswordRequired)
        {
            throw new CryptographicException($"MCU rejected handshake with status: {resp.StatusCode}.");
        }

        if (!_crypto.VerifyCertAndCompleteHandshake(
                _rootCaPublicKeyXY,
                _cachedCert,
                resp,
                appSalt,
                appPubXY,
                out byte[] sessionKey,
                out uint sessionId))
        {
            _cachedCert = null;
            throw new CryptographicException("Device authentication failed: untrusted Factory CA certificate or invalid MCU signature.");
        }

        ZeroizeSessionKeyOnly();
        _sessionKey = sessionKey;
        _sessionId = sessionId;
        _txCounter = 0;
        _expectedRxCounter = 0;
        IsPasswordRequired = resp.StatusCode == SecureStatusCode.PasswordRequired;
    }

    /// <summary>
    /// Cho biết bộ đếm gói tin đã chạm ngưỡng cần Re-keying hay chưa.
    /// </summary>
    public bool RequiresRekey => _txCounter >= RekeyThreshold;

    /// <summary>
    /// Mã hóa khung plaintext và bọc vào Modbus RTU FC <c>0x64 SubFC 0x03</c>.
    /// </summary>
    public byte[] EncryptAndWrap(byte slaveId, ReadOnlySpan<byte> innerPlaintext)
    {
        if (_sessionKey is null)
        {
            throw new InvalidOperationException("Secure session is not established.");
        }

        byte[] envelope = _crypto.EncryptFrame(_sessionKey, _sessionId, _txCounter++, innerPlaintext);
        return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, SecureWireConstants.SubFcSecureData, envelope);
    }

    /// <summary>
    /// Mở bọc FC <c>0x64 SubFC 0x03</c>, xác thực Poly1305 Tag + Anti-Replay và giải mã payload.
    /// </summary>
    public byte[] UnwrapAndDecrypt(ReadOnlySpan<byte> rxFrame)
    {
        if (_sessionKey is null)
        {
            throw new InvalidOperationException("Secure session is not established.");
        }

        if (!SecureWireCodec.TryUnwrapModbusFc64RtuFrame(rxFrame, out _, out byte subFc, out ReadOnlySpan<byte> envelope) ||
            subFc != SecureWireConstants.SubFcSecureData)
        {
            throw new CryptographicException("Invalid FC 0x64 SecureData response frame.");
        }

        if (!_crypto.TryDecryptFrame(_sessionKey, _sessionId, _expectedRxCounter, envelope, out ulong rxCounter, out byte[] plaintext))
        {
            throw new CryptographicException("Poly1305 authentication or anti-replay verification failed.");
        }

        _expectedRxCounter = rxCounter + 1;
        return plaintext;
    }

    /// <summary>
    /// Xóa trắng khóa phiên khỏi RAM.
    /// </summary>
    public void Zeroize()
    {
        ZeroizeSessionKeyOnly();
        _cachedCert = null;
        IsPasswordRequired = false;
    }

    private void ZeroizeSessionKeyOnly()
    {
        if (_sessionKey is not null)
        {
            CryptographicOperations.ZeroMemory(_sessionKey);
            _sessionKey = null;
        }
        _sessionId = 0;
        _txCounter = 0;
        _expectedRxCounter = 0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        Zeroize();
        CryptographicOperations.ZeroMemory(_vendorSecret);
        _disposed = true;
    }
}
