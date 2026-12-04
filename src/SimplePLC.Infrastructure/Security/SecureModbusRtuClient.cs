using System.Buffers.Binary;
using System.Text;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Protocol.Cryptography;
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
        byte defaultSlaveId = 1)
    {
        _rawTransport = rawTransport ?? throw new ArgumentNullException(nameof(rawTransport));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _defaultSlaveId = defaultSlaveId;
    }

    /// <summary>
    /// Thực hiện bắt tay thiết lập đường hầm bảo mật với thiết bị.
    /// </summary>
    public Task ConnectAsync(CancellationToken cancellationToken = default)
        => _session.EstablishAsync(_defaultSlaveId, _rawTransport, cancellationToken);

    /// <summary>
    /// Gửi lệnh mở khóa mật khẩu PLC bên trong đường hầm mã hóa (<c>SubCmd 0x10</c>).
    /// </summary>
    public async Task<bool> UnlockPlcAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] innerCmd = SecureWireCodec.WrapModbusFc64RtuFrame(
            _defaultSlaveId,
            SecureWireConstants.SubCmdAuthUnlock,
            Encoding.UTF8.GetBytes(password));

        byte[] innerResp = await SendEncryptedAsync(_defaultSlaveId, innerCmd, cancellationToken).ConfigureAwait(false);
        return SecureWireCodec.TryUnwrapModbusFc64RtuFrame(innerResp.AsMemory(), out _, out byte subCmd, out ReadOnlyMemory<byte> payload) &&
               subCmd == SecureWireConstants.SubCmdAuthUnlock &&
               payload.Length >= 1 &&
               payload.Span[0] == (byte)SecureStatusCode.Ok;
    }

    /// <inheritdoc />
    public async Task<ushort[]> ReadHoldingRegistersAsync(
        byte slaveId,
        ushort startAddress,
        ushort count,
        CancellationToken cancellationToken = default)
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
        byte[] req = BuildFc10Request(slaveId, startAddress, values.Span);
        byte[] resp = await SendEncryptedAsync(slaveId, req, cancellationToken).ConfigureAwait(false);
        ValidateInnerResponse(resp, 0x10);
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
        if (!_session.IsEstablished || _session.RequiresRekey)
        {
            await _session.EstablishAsync(slaveId, _rawTransport, ct).ConfigureAwait(false);
        }

        byte[] txFrame = _session.EncryptAndWrap(slaveId, innerPlaintext);
        byte[] rxFrame = await _rawTransport(txFrame, ct).ConfigureAwait(false);
        return _session.UnwrapAndDecrypt(rxFrame);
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
            throw new InvalidOperationException($"MCU returned Modbus exception 0x{resp[2]:X2} for FC 0x{expectedFc:X2}.");
        }

        if (resp[1] != expectedFc)
        {
            throw new InvalidDataException($"Unexpected inner Modbus FC 0x{resp[1]:X2} (expected 0x{expectedFc:X2}).");
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _session.Dispose();
            _disposed = true;
        }
        return ValueTask.CompletedTask;
    }
}
