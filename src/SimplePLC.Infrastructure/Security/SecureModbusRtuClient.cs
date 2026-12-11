using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Enums;
using SimplePLC.Protocol.Exceptions;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Client Modbus RTU bảo mật triển khai <see cref="IModbusClient"/>, tự động bắt tay PKI,
/// mã hóa toàn bộ lệnh đọc/ghi thanh ghi qua đường hầm <c>FC 0x64</c> ChaCha20-Poly1305
/// và tự động Re-keying khi chạm ngưỡng bộ đếm gói tin.
/// </summary>
public sealed class SecureModbusRtuClient : IModbusClient
{
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> _rawTransport;
    private readonly SecureTunnelSession _session;
    private readonly byte _defaultSlaveId;
    private readonly IAsyncDisposable? _ownedTransport;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private bool _disposed;

    /// <inheritdoc />
    public bool IsConnected => _session.IsEstablished && !_disposed;

    /// <summary>
    /// Phiên bảo mật nội bộ (phục vụ kiểm tra chứng chỉ, SessionId, hoặc cấu hình RekeyThreshold).
    /// </summary>
    public SecureTunnelSession Session => _session;

    /// <summary>
    /// Khởi tạo <see cref="SecureModbusRtuClient"/>.
    /// </summary>
    public SecureModbusRtuClient(
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> rawTransport,
        SecureTunnelSession session,
        byte defaultSlaveId = 1,
        IAsyncDisposable? ownedTransport = null)
    {
        _rawTransport = rawTransport ?? throw new ArgumentNullException(nameof(rawTransport));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _defaultSlaveId = defaultSlaveId;
        _ownedTransport = ownedTransport;
    }

    /// <summary>
    /// Thực hiện bắt tay thiết lập đường hầm bảo mật với thiết bị.
    /// </summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _session.EstablishAsync(_defaultSlaveId, _rawTransport, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    /// <summary>
    /// Gửi lệnh mở khóa mật khẩu PLC bên trong đường hầm mã hóa (<c>SubCmd 0x10</c>).
    /// </summary>
    public async Task<bool> UnlockPlcAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] utf8Pwd = Encoding.UTF8.GetBytes(password);
        byte[] innerCmd = SecureWireCodec.WrapModbusFc64RtuFrame(
            _defaultSlaveId,
            SecureWireConstants.SubCmdAuthUnlock,
            utf8Pwd);

        try
        {
            byte[] innerResp = await SendEncryptedAsync(_defaultSlaveId, innerCmd, cancellationToken).ConfigureAwait(false);
            return SecureWireCodec.TryUnwrapModbusFc64RtuFrame(innerResp.AsMemory(), out _, out byte subCmd, out ReadOnlyMemory<byte> payload) &&
                   subCmd == SecureWireConstants.SubCmdAuthUnlock &&
                   payload.Length >= 1 &&
                   payload.Span[0] == (byte)SecureStatusCode.Ok;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8Pwd);
            CryptographicOperations.ZeroMemory(innerCmd);
        }
    }

    /// <summary>
    /// Thiết lập hoặc thay đổi mật khẩu bảo vệ PLC bên trong đường hầm mã hóa (<c>SubCmd 0x11 — AUTH_SET_PWD</c>).
    /// </summary>
    /// <param name="newPassword">Mật khẩu mới.</param>
    /// <param name="cancellationToken">Token hủy tác vụ.</param>
    /// <returns>Mã trạng thái phản hồi từ MCU (<see cref="SecureStatusCode"/>).</returns>
    public async Task<SecureStatusCode> SetPlcPasswordAsync(string newPassword, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(newPassword);

        byte[] salt = RandomNumberGenerator.GetBytes(SecureWireConstants.SaltSize);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(newPassword, salt, 1000, HashAlgorithmName.SHA256, 32);

        byte[] payload = new byte[SecureWireConstants.SaltSize + 32];
        salt.CopyTo(payload, 0);
        hash.CopyTo(payload, SecureWireConstants.SaltSize);
        CryptographicOperations.ZeroMemory(hash);

        return await SendInnerAuthCommandAsync(SecureWireConstants.SubCmdAuthSetPwd, payload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Xóa mật khẩu bảo vệ PLC bên trong đường hầm mã hóa (<c>SubCmd 0x12 — AUTH_CLEAR_PWD</c>).
    /// </summary>
    /// <param name="currentPassword">Mật khẩu hiện tại.</param>
    /// <param name="cancellationToken">Token hủy tác vụ.</param>
    /// <returns>Mã trạng thái phản hồi từ MCU (<see cref="SecureStatusCode"/>).</returns>
    public Task<SecureStatusCode> ClearPlcPasswordAsync(string currentPassword, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(currentPassword);
        byte[] utf8Pwd = Encoding.UTF8.GetBytes(currentPassword);
        try
        {
            return SendInnerAuthCommandAsync(SecureWireConstants.SubCmdAuthClearPwd, utf8Pwd, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8Pwd);
        }
    }

    private async Task<SecureStatusCode> SendInnerAuthCommandAsync(
        byte subCmd,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        byte[] innerCmd = SecureWireCodec.WrapModbusFc64RtuFrame(_defaultSlaveId, subCmd, payload);
        byte[] innerResp;
        try
        {
            innerResp = await SendEncryptedAsync(_defaultSlaveId, innerCmd, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(innerCmd);
        }

        if (SecureWireCodec.TryUnwrapModbusFc64RtuFrame(innerResp.AsMemory(), out _, out byte respSubCmd, out ReadOnlyMemory<byte> respPayload) &&
            respSubCmd == subCmd &&
            respPayload.Length >= 1)
        {
            return (SecureStatusCode)respPayload.Span[0];
        }

        // Modbus Illegal Function (0x01) từ Firmware Phase 1 tương đương NotSupported
        if (innerResp.Length >= 3 && (innerResp[1] & 0x80) != 0 && innerResp[2] == 0x01)
        {
            return SecureStatusCode.NotSupported;
        }

        return SecureStatusCode.InvalidToken;
    }

    /// <inheritdoc />
    public async Task<ushort[]> ReadHoldingRegistersAsync(
        byte slaveId,
        ushort startAddress,
        ushort count,
        CancellationToken cancellationToken = default)
    {
        if (count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Modbus FC03 register count must be at least 1.");
        }

        if (count <= SecureWireConstants.MaxSecureReadRegisters)
        {
            return await ReadHoldingRegistersSingleChunkAsync(slaveId, startAddress, count, cancellationToken).ConfigureAwait(false);
        }

        var result = new ushort[count];
        int offset = 0;
        while (offset < count)
        {
            ushort chunkCount = (ushort)Math.Min(SecureWireConstants.MaxSecureReadRegisters, count - offset);
            ushort chunkAddress = (ushort)(startAddress + offset);
            ushort[] chunk = await ReadHoldingRegistersSingleChunkAsync(slaveId, chunkAddress, chunkCount, cancellationToken).ConfigureAwait(false);
            Array.Copy(chunk, 0, result, offset, chunkCount);
            offset += chunkCount;
        }

        return result;
    }

    private async Task<ushort[]> ReadHoldingRegistersSingleChunkAsync(
        byte slaveId,
        ushort startAddress,
        ushort count,
        CancellationToken cancellationToken)
    {
        byte[] req = BuildFc03Request(slaveId, startAddress, count);
        byte[] resp = await SendEncryptedAsync(slaveId, req, cancellationToken).ConfigureAwait(false);
        ValidateInnerResponse(resp, 0x03);

        int expectedBytes = count * 2;
        if (resp.Length < 5 + expectedBytes || resp[2] != expectedBytes)
        {
            throw new InvalidDataException("Invalid FC 0x03 response length.");
        }

        var values = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = BinaryPrimitives.ReadUInt16BigEndian(resp.AsSpan(3 + i * 2, 2));
        }
        return values;
    }

    /// <inheritdoc />
    public async Task WriteMultipleRegistersAsync(
        byte slaveId,
        ushort startAddress,
        ReadOnlyMemory<ushort> values,
        CancellationToken cancellationToken = default)
    {
        if (values.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(values), values.Length, "Modbus FC16 register count must be at least 1.");
        }

        if (values.Length <= SecureWireConstants.MaxSecureWriteRegisters)
        {
            byte[] req = BuildFc10Request(slaveId, startAddress, values.Span);
            byte[] resp = await SendEncryptedAsync(slaveId, req, cancellationToken).ConfigureAwait(false);
            ValidateInnerResponse(resp, 0x10);
            return;
        }

        int offset = 0;
        while (offset < values.Length)
        {
            int chunkCount = Math.Min(SecureWireConstants.MaxSecureWriteRegisters, values.Length - offset);
            ushort chunkAddress = (ushort)(startAddress + offset);
            byte[] req = BuildFc10Request(slaveId, chunkAddress, values.Span.Slice(offset, chunkCount));
            byte[] resp = await SendEncryptedAsync(slaveId, req, cancellationToken).ConfigureAwait(false);
            ValidateInnerResponse(resp, 0x10);
            offset += chunkCount;
        }
    }

    /// <inheritdoc />
    public async Task WriteSingleRegisterAsync(
        byte slaveId,
        ushort address,
        ushort value,
        CancellationToken cancellationToken = default)
    {
        byte[] req = BuildFc06Request(slaveId, address, value);
        byte[] resp = await SendEncryptedAsync(slaveId, req, cancellationToken).ConfigureAwait(false);
        ValidateInnerResponse(resp, 0x06);
    }

    private async Task<byte[]> SendEncryptedAsync(byte slaveId, byte[] innerPlaintext, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_session.IsEstablished || _session.RequiresRekey)
            {
                await _session.EstablishAsync(slaveId, _rawTransport, ct).ConfigureAwait(false);
            }

            byte[] txFrame = _session.EncryptAndWrap(slaveId, innerPlaintext);
            byte[] rxFrame = await _rawTransport(txFrame, ct).ConfigureAwait(false);
            return _session.UnwrapAndDecrypt(rxFrame);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static byte[] BuildFc03Request(byte slaveId, ushort startAddress, ushort count)
    {
        var frame = new byte[8];
        frame[0] = slaveId;
        frame[1] = 0x03;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4, 2), count);
        AppendCrc(frame);
        return frame;
    }

    private static byte[] BuildFc06Request(byte slaveId, ushort address, ushort value)
    {
        var frame = new byte[8];
        frame[0] = slaveId;
        frame[1] = 0x06;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2, 2), address);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4, 2), value);
        AppendCrc(frame);
        return frame;
    }

    private static byte[] BuildFc10Request(byte slaveId, ushort startAddress, ReadOnlySpan<ushort> values)
    {
        if (values.Length < 1 || values.Length > SecureWireConstants.MaxSecureWriteRegisters)
        {
            throw new ArgumentOutOfRangeException(
                nameof(values),
                values.Length,
                $"FC 0x10 register count over secure tunnel must be between 1 and {SecureWireConstants.MaxSecureWriteRegisters}.");
        }

        byte byteCount = (byte)(values.Length * 2);
        var frame = new byte[9 + byteCount];
        frame[0] = slaveId;
        frame[1] = 0x10;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2, 2), startAddress);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4, 2), (ushort)values.Length);
        frame[6] = byteCount;
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(7 + i * 2, 2), values[i]);
        }
        AppendCrc(frame);
        return frame;
    }

    private static void AppendCrc(byte[] frame)
    {
        ushort crc = Crc16Modbus.Compute(frame.AsSpan(0, frame.Length - 2));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(frame.Length - 2, 2), crc);
    }

    private static void ValidateInnerResponse(ReadOnlySpan<byte> resp, byte expectedFc)
    {
        if (resp.Length < 5)
        {
            throw new InvalidDataException("Inner Modbus response too short.");
        }

        if ((resp[1] & 0x80) != 0)
        {
            throw new ModbusProtocolException(resp[0], expectedFc, (ModbusExceptionCode)resp[2]);
        }

        if (resp[1] != expectedFc)
        {
            throw new InvalidDataException($"Unexpected inner Modbus FC 0x{resp[1]:X2} (expected 0x{expectedFc:X2}).");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _session.Dispose();
            if (_ownedTransport is not null)
            {
                await _ownedTransport.DisposeAsync().ConfigureAwait(false);
            }
            _ioLock.Dispose();
            _disposed = true;
        }
    }
}
