using System.Buffers.Binary;
using System.Security.Cryptography;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Mô-đun bảo mật phía MCU (<c>STM32 Firmware Simulator</c>) thực thi
/// <c>SPLC-SPEC-SECURITY-001</c> v2.0: cấp chứng chỉ 144B, bắt tay ECDH+ECDSA,
/// đường hầm ChaCha20-Poly1305, Silent Drop, Penalty Lockout và mật khẩu PLC.
/// </summary>
public sealed class McuSecurityModule : IDisposable
{
    private const int MaxFailedAttempts = 3;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromSeconds(5);

    private readonly DeviceCertificate _deviceCertificate;
    private readonly byte[] _devicePrivateKeyD;
    private readonly byte[] _vendorSecret;
    private readonly TimeProvider _timeProvider;
    private readonly ManagedSecureCryptoEngine _crypto = new();

    private readonly Queue<DateTimeOffset> _failedAttempts = new();
    private DateTimeOffset? _lockoutUntil;

    private byte[]? _sessionKey;
    private uint _sessionId;
    private ulong _txCounter;
    private ulong _expectedRxCounter;
    private byte[] _lastMcuSalt = Array.Empty<byte>();

    private byte[]? _passwordSalt;
    private byte[]? _passwordHash;
    private bool _isUnlocked;
    private bool _disposed;

    /// <summary>
    /// Nếu <c>true</c>, MCU từ chối (Silent Drop) mọi khung Modbus plaintext (<c>0x03/0x06/0x10</c>).
    /// </summary>
    public bool StrictSecurityEnforced { get; set; }

    /// <summary>
    /// Cho biết MCU hiện có đang trong trạng thái có phiên Secure Tunnel hoạt động hay không.
    /// </summary>
    public bool HasActiveSession => _sessionKey is not null;

    /// <summary>
    /// Cho biết MCU có đang khóa bởi mật khẩu PLC hay không.
    /// </summary>
    public bool IsPasswordLocked => _passwordHash is not null && !_isUnlocked;

    /// <summary>
    /// Khởi tạo <see cref="McuSecurityModule"/> với chứng chỉ xuất xưởng và khóa bí mật thiết bị.
    /// </summary>
    /// <param name="deviceCertificate">Chứng chỉ thiết bị 144 bytes ký bởi Factory Root CA.</param>
    /// <param name="devicePrivateKeyD">Khóa bí mật ECDSA P-256 của thiết bị (32 bytes).</param>
    /// <param name="vendorSecret">Khóa bí mật xác thực <c>vendor_token</c> (32 bytes).</param>
    /// <param name="timeProvider">Bộ cung cấp thời gian (mặc định <see cref="TimeProvider.System"/>).</param>
    public McuSecurityModule(
        DeviceCertificate deviceCertificate,
        byte[] devicePrivateKeyD,
        byte[] vendorSecret,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(deviceCertificate);
        if (devicePrivateKeyD is null || devicePrivateKeyD.Length != SecureWireConstants.PrivateKeySize)
        {
            throw new ArgumentException("DevicePrivateKeyD must be 32 bytes.", nameof(devicePrivateKeyD));
        }

        _deviceCertificate = deviceCertificate;
        _devicePrivateKeyD = (byte[])devicePrivateKeyD.Clone();
        _vendorSecret = (byte[])vendorSecret.Clone();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Tạo nhanh một cặp <c>(McuSecurityModule, RootCaPublicKeyXY)</c> phục vụ kiểm thử hoặc mô phỏng.
    /// </summary>
    public static (McuSecurityModule Module, byte[] RootCaPublicKeyXY) CreateProvisionedForTesting(
        byte[] vendorSecret,
        byte[]? uid96Bit = null,
        bool strictSecurityEnforced = false,
        TimeProvider? timeProvider = null)
    {
        using var rootCa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters caParams = rootCa.ExportParameters(true);
        byte[] rootCaPubXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(caParams);

        using var devKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters devParams = devKey.ExportParameters(true);
        byte[] devPubXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(devParams);

        byte[] uid = uid96Bit ?? new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80, 0x90, 0xA0, 0xB0, 0xC0 };
        var unsignedCert = new DeviceCertificate(uid, 0x0200, 0x0001, devPubXY, new byte[64]);
        byte[] certBuf = new byte[SecureWireConstants.DeviceCertSize];
        SecureWireCodec.EncodeDeviceCertificate(unsignedCert, certBuf);

        byte[] caSig = ManagedSecureCryptoEngine.SignDataP256(caParams.D!, rootCaPubXY, certBuf[..80]);
        var signedCert = unsignedCert with { FactoryCaSignatureRS = caSig };

        var module = new McuSecurityModule(signedCert, devParams.D!, vendorSecret, timeProvider)
        {
            StrictSecurityEnforced = strictSecurityEnforced
        };
        return (module, rootCaPubXY);
    }

    /// <summary>
    /// Cài đặt mật khẩu bảo vệ logic PLC trên MCU (băm PBKDF2-HMAC-SHA256).
    /// </summary>
    public void SetPlcPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] salt = new byte[SecureWireConstants.SaltSize];
        RandomNumberGenerator.Fill(salt);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 10_000, HashAlgorithmName.SHA256, 32);

        _passwordSalt = salt;
        _passwordHash = hash;
        _isUnlocked = false;
    }

    /// <summary>
    /// Hủy khóa phiên hiện tại khỏi RAM (Zeroization).
    /// </summary>
    public void ZeroizeSession()
    {
        if (_sessionKey is not null)
        {
            CryptographicOperations.ZeroMemory(_sessionKey);
            _sessionKey = null;
        }

        _sessionId = 0;
        _txCounter = 0;
        _expectedRxCounter = 0;
        _isUnlocked = false;
    }

    /// <summary>
    /// Xử lý khung Modbus RTU FC <c>0x64</c> đến từ đường truyền.
    /// Trả về mảng rỗng nếu bị Silent Drop (sai token, sai Poly1305 Tag, đang Lockout hoặc Replay).
    /// </summary>
    public async Task<byte[]> ProcessFc64FrameAsync(
        byte slaveId,
        byte subFunction,
        ReadOnlyMemory<byte> payload,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> innerModbusDispatcher,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsLockedOut())
        {
            return Array.Empty<byte>(); // Silent Drop during Penalty Lockout
        }

        return subFunction switch
        {
            SecureWireConstants.SubFcGetCert => HandleGetCert(slaveId),
            SecureWireConstants.SubFcHandshakeReq => HandleHandshakeReq(slaveId, payload.Span),
            SecureWireConstants.SubFcSecureData => await HandleSecureDataAsync(
                slaveId,
                payload,
                innerModbusDispatcher,
                ct).ConfigureAwait(false),
            _ => Array.Empty<byte>()
        };
    }

    private byte[] HandleGetCert(byte slaveId)
    {
        Span<byte> certBytes = stackalloc byte[SecureWireConstants.DeviceCertSize];
        SecureWireCodec.EncodeDeviceCertificate(_deviceCertificate, certBytes);
        return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, SecureWireConstants.SubFcGetCert, certBytes);
    }

    private byte[] HandleHandshakeReq(byte slaveId, ReadOnlySpan<byte> payload)
    {
        if (payload.Length != SecureWireConstants.HandshakeReqSize)
        {
            return Array.Empty<byte>();
        }

        HandshakeRequest req;
        try
        {
            req = SecureWireCodec.DecodeHandshakeRequest(payload);
        }
        catch (InvalidDataException)
        {
            return Array.Empty<byte>();
        }

        byte[] expectedToken = ManagedSecureCryptoEngine.ComputeVendorToken(req.AppSalt, req.AppPublicKeyXY, _vendorSecret);
        if (!CryptographicOperations.FixedTimeEquals(req.VendorToken, expectedToken))
        {
            RecordHandshakeFailure();
            return Array.Empty<byte>(); // Silent Drop on invalid vendor_token
        }

        _failedAttempts.Clear();
        ZeroizeSession();

        using var mcuEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] mcuPubXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(mcuEcdh.ExportParameters(false));
        byte[] mcuSalt = new byte[SecureWireConstants.SaltSize];
        RandomNumberGenerator.Fill(mcuSalt);
        _lastMcuSalt = mcuSalt;

        byte[] sharedSecret = ManagedSecureCryptoEngine.DeriveEcdhSharedSecret(mcuEcdh, req.AppPublicKeyXY);
        try
        {
            ManagedSecureCryptoEngine.DeriveSessionKeys(sharedSecret, req.AppSalt, mcuSalt, out byte[] sessionKey, out uint sessionId);
            _sessionKey = sessionKey;
            _sessionId = sessionId;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
        }

        byte[] challengeInput = ManagedSecureCryptoEngine.BuildChallengeInput(
            req.AppSalt,
            mcuSalt,
            mcuPubXY,
            req.AppPublicKeyXY);
        byte[] challengeSig = ManagedSecureCryptoEngine.SignDataP256(
            _devicePrivateKeyD,
            _deviceCertificate.DevicePublicKeyXY,
            challengeInput);

        SecureStatusCode status = _passwordHash is not null
            ? SecureStatusCode.PasswordRequired
            : SecureStatusCode.Ok;

        var resp = new HandshakeResponse(status, 0x20, mcuPubXY, mcuSalt, challengeSig);
        Span<byte> respBytes = stackalloc byte[SecureWireConstants.HandshakeRespSize];
        SecureWireCodec.EncodeHandshakeResponse(resp, respBytes);
        return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, SecureWireConstants.SubFcHandshakeResp, respBytes);
    }

    private async Task<byte[]> HandleSecureDataAsync(
        byte slaveId,
        ReadOnlyMemory<byte> encryptedEnvelope,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> innerModbusDispatcher,
        CancellationToken ct)
    {
        if (_sessionKey is null)
        {
            return Array.Empty<byte>();
        }

        if (!_crypto.TryDecryptFrame(
                _sessionKey,
                _sessionId,
                _expectedRxCounter,
                encryptedEnvelope.Span,
                out ulong rxCounter,
                out byte[] innerPlaintext))
        {
            return Array.Empty<byte>(); // Silent Drop on bad Poly1305 tag or Replay
        }

        _expectedRxCounter = rxCounter + 1;

        byte[] innerResponse;
        if (innerPlaintext.Length >= 5 && innerPlaintext[1] == SecureWireConstants.ModbusFunctionSecure)
        {
            innerResponse = HandleInnerSecurityCommand(slaveId, innerPlaintext);
        }
        else if (IsPasswordLocked)
        {
            innerResponse = BuildInnerException(slaveId, innerPlaintext.Length > 1 ? innerPlaintext[1] : (byte)0x03, 0x04);
        }
        else
        {
            innerResponse = await innerModbusDispatcher(innerPlaintext, ct).ConfigureAwait(false);
        }

        if (innerResponse.Length == 0)
        {
            return Array.Empty<byte>();
        }

        byte[] encryptedResp = _crypto.EncryptFrame(_sessionKey, _sessionId, _txCounter++, innerResponse);
        return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, SecureWireConstants.SubFcSecureData, encryptedResp);
    }

    private byte[] HandleInnerSecurityCommand(byte slaveId, ReadOnlySpan<byte> innerFrame)
    {
        if (!SecureWireCodec.TryUnwrapModbusFc64RtuFrame(innerFrame, out _, out byte subCmd, out ReadOnlySpan<byte> payload))
        {
            return BuildInnerException(slaveId, SecureWireConstants.ModbusFunctionSecure, 0x03);
        }

        if (subCmd == SecureWireConstants.SubCmdAuthUnlock)
        {
            if (_passwordSalt is null || _passwordHash is null)
            {
                _isUnlocked = true;
                return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, subCmd, new[] { (byte)SecureStatusCode.Ok });
            }

            string candidate = System.Text.Encoding.UTF8.GetString(payload);
            byte[] candidateHash = Rfc2898DeriveBytes.Pbkdf2(candidate, _passwordSalt, 10_000, HashAlgorithmName.SHA256, 32);
            bool match = CryptographicOperations.FixedTimeEquals(candidateHash, _passwordHash);
            CryptographicOperations.ZeroMemory(candidateHash);

            if (match)
            {
                _isUnlocked = true;
                return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, subCmd, new[] { (byte)SecureStatusCode.Ok });
            }

            return SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, subCmd, new[] { (byte)SecureStatusCode.InvalidToken });
        }

        return BuildInnerException(slaveId, SecureWireConstants.ModbusFunctionSecure, 0x01);
    }

    private static byte[] BuildInnerException(byte slaveId, byte functionCode, byte exceptionCode)
    {
        var frame = new byte[5];
        frame[0] = slaveId;
        frame[1] = (byte)(functionCode | 0x80);
        frame[2] = exceptionCode;
        ushort crc = Crc16Modbus.Compute(frame.AsSpan(0, 3));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3, 2), crc);
        return frame;
    }

    private bool IsLockedOut()
    {
        if (_lockoutUntil is null)
        {
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now < _lockoutUntil.Value)
        {
            return true;
        }

        _lockoutUntil = null;
        _failedAttempts.Clear();
        return false;
    }

    private void RecordHandshakeFailure()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        while (_failedAttempts.Count > 0 && now - _failedAttempts.Peek() > FailureWindow)
        {
            _failedAttempts.Dequeue();
        }

        _failedAttempts.Enqueue(now);
        if (_failedAttempts.Count >= MaxFailedAttempts)
        {
            _lockoutUntil = now + LockoutDuration;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ZeroizeSession();
        CryptographicOperations.ZeroMemory(_devicePrivateKeyD);
        CryptographicOperations.ZeroMemory(_vendorSecret);
        if (_passwordHash is not null) CryptographicOperations.ZeroMemory(_passwordHash);
        _crypto.Dispose();
        _disposed = true;
    }
}
