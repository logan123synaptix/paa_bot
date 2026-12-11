using System.Buffers.Binary;
using System.Security.Cryptography;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Enums;
using SimplePLC.Protocol.Exceptions;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Quản lý vòng đời phiên Secure Tunnel phía SynaptiX IDE:
/// lưu cache chứng chỉ thiết bị, bắt tay 2 bước, theo dõi bộ đếm gói tin và tự động Re-key.
/// </summary>
public sealed class SecureTunnelSession : IDisposable
{
    private readonly ISecureChannelProvider _crypto;
    private readonly ISecureWireFramer _framer;
    private readonly byte[] _rootCaPublicKeyXY;
    private readonly byte[] _vendorSecret;

    private DeviceCertificate? _cachedCert;
    private byte[]? _txKey;
    private byte[]? _rxKey;
    private uint _sessionId;
    private ulong _txCounter;
    private ulong _expectedRxCounter;
    private bool _disposed;

    /// <summary>
    /// Ngưỡng số gói tin gửi đi trước khi tự động Re-keying (mặc định <c>1,000,000</c> gói).
    /// </summary>
    public ulong RekeyThreshold { get; set; } = 1_000_000UL;

    /// <summary>
    /// Trạng thái phiên đã thiết lập khóa mã hóa hay chưa.
    /// </summary>
    public bool IsEstablished => _txKey is not null && _rxKey is not null;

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
        byte[]? rootCaPublicKeyXY,
        byte[]? vendorSecret,
        ISecureWireFramer? framer = null)
    {
        ArgumentNullException.ThrowIfNull(crypto);
        _crypto = crypto;
        _framer = framer ?? RtuSecureWireFramer.Instance;
        _rootCaPublicKeyXY = rootCaPublicKeyXY is { Length: > 0 } ? (byte[])rootCaPublicKeyXY.Clone() : Array.Empty<byte>();
        _vendorSecret = vendorSecret is { Length: > 0 } ? (byte[])vendorSecret.Clone() : Array.Empty<byte>();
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
            byte[] getCertReq = _framer.Wrap(
                slaveId,
                SecureWireConstants.SubFcGetCert,
                ReadOnlySpan<byte>.Empty);

            byte[] certRespFrame = await transport(getCertReq, ct).ConfigureAwait(false);
            if (!_framer.TryUnwrap(certRespFrame.AsMemory(), out _, out byte subFc, out ReadOnlyMemory<byte> certBytes) ||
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

        byte[] wrappedReq = _framer.Wrap(slaveId, SecureWireConstants.SubFcHandshakeReq, reqBytes);
        byte[] wrappedResp = await transport(wrappedReq, ct).ConfigureAwait(false);

        if (!_framer.TryUnwrap(wrappedResp.AsMemory(), out _, out byte respSubFc, out ReadOnlyMemory<byte> respBytes) ||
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
                out byte[] txKey,
                out byte[] rxKey,
                out uint sessionId))
        {
            _cachedCert = null;
            throw new CryptographicException("Device authentication failed: untrusted Factory CA certificate or invalid MCU signature.");
        }

        ZeroizeSessionKeyOnly();
        _txKey = txKey;
        _rxKey = rxKey;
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
        if (_txKey is null)
        {
            throw new InvalidOperationException("Secure session is not established.");
        }

        byte[] envelope = _crypto.EncryptFrame(_txKey, _sessionId, _txCounter++, innerPlaintext);
        return _framer.Wrap(slaveId, SecureWireConstants.SubFcSecureData, envelope);
    }

    /// <summary>
    /// Mở bọc FC <c>0x64 SubFC 0x03</c>, xác thực Poly1305 Tag + Anti-Replay và giải mã payload.
    /// </summary>
    public byte[] UnwrapAndDecrypt(ReadOnlySpan<byte> rxFrame)
    {
        if (_rxKey is null)
        {
            throw new InvalidOperationException("Secure session is not established.");
        }

        if (!_framer.TryUnwrap(rxFrame, out _, out byte subFc, out ReadOnlySpan<byte> envelope) ||
            subFc != SecureWireConstants.SubFcSecureData)
        {
            if (TryExtractOuterFc64Exception(rxFrame, out byte exSlaveId, out byte exCode))
            {
                throw new ModbusProtocolException(exSlaveId, SecureWireConstants.ModbusFunctionSecure, (ModbusExceptionCode)exCode);
            }

            throw new CryptographicException("Invalid FC 0x64 SecureData response frame.");
        }

        if (!_crypto.TryDecryptFrame(_rxKey, _sessionId, _expectedRxCounter, envelope, out ulong rxCounter, out byte[] plaintext))
        {
            throw new CryptographicException("Poly1305 authentication or anti-replay verification failed.");
        }

        if (rxCounter == ulong.MaxValue)
        {
            ZeroizeSessionKeyOnly();
            throw new CryptographicException("Session RX counter exhausted; rekey required.");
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

    private static bool TryExtractOuterFc64Exception(ReadOnlySpan<byte> rxFrame, out byte slaveId, out byte exceptionCode)
    {
        // Modbus RTU Exception frame: [SlaveId][0xE4][ExceptionCode][CRC_Lo][CRC_Hi]
        if (rxFrame.Length == 5 && rxFrame[1] == SecureWireConstants.ModbusFunctionSecureException)
        {
            ushort expectedCrc = Crc16Modbus.Compute(rxFrame[..3]);
            ushort actualCrc = BinaryPrimitives.ReadUInt16LittleEndian(rxFrame[3..5]);
            if (expectedCrc == actualCrc)
            {
                slaveId = rxFrame[0];
                exceptionCode = rxFrame[2];
                return true;
            }
        }

        // Modbus TCP MBAP Exception frame: [TxId 2B][Proto 0x0000][Len 0x0003][UnitId][0xE4][ExceptionCode]
        if (rxFrame.Length == 9 &&
            rxFrame[2] == 0x00 &&
            rxFrame[3] == 0x00 &&
            BinaryPrimitives.ReadUInt16BigEndian(rxFrame[4..6]) == 3 &&
            rxFrame[7] == SecureWireConstants.ModbusFunctionSecureException)
        {
            slaveId = rxFrame[6];
            exceptionCode = rxFrame[8];
            return true;
        }

        slaveId = 0;
        exceptionCode = 0;
        return false;
    }

    private void ZeroizeSessionKeyOnly()
    {
        if (_txKey is not null)
        {
            CryptographicOperations.ZeroMemory(_txKey);
            _txKey = null;
        }
        if (_rxKey is not null)
        {
            CryptographicOperations.ZeroMemory(_rxKey);
            _rxKey = null;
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
        if (_crypto is IDisposable disposableCrypto)
        {
            disposableCrypto.Dispose();
        }
        _disposed = true;
    }
}
