using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Trừu tượng hóa cơ chế đóng gói và bóc tách khung Modbus <c>FC 0x64</c>
/// trên các tầng vận chuyển khác nhau (RTU / USB-CDC hoặc Modbus TCP MBAP).
/// </summary>
public interface ISecureWireFramer
{
    /// <summary>
    /// Đóng gói payload vào khung truyền <c>FC 0x64</c>.
    /// </summary>
    /// <param name="slaveId">Địa chỉ nút PLC / Unit ID.</param>
    /// <param name="subFunction">Mã hàm phụ (<c>0x01..0x04</c>).</param>
    /// <param name="payload">Nội dung bên trong.</param>
    /// <returns>Khung truyền hoàn chỉnh sẵn sàng gửi ra transport.</returns>
    byte[] Wrap(byte slaveId, byte subFunction, ReadOnlySpan<byte> payload);

    /// <summary>
    /// Kiểm tra tính hợp lệ và bóc tách payload từ khung nhận <c>FC 0x64</c>.
    /// </summary>
    /// <param name="frame">Khung dữ liệu thô nhận được.</param>
    /// <param name="slaveId">Địa chỉ nút PLC / Unit ID trích xuất.</param>
    /// <param name="subFunction">Mã hàm phụ trích xuất.</param>
    /// <param name="payload">Vùng dữ liệu bên trong.</param>
    /// <returns><c>true</c> nếu khung hợp lệ.</returns>
    bool TryUnwrap(ReadOnlySpan<byte> frame, out byte slaveId, out byte subFunction, out ReadOnlySpan<byte> payload);

    /// <summary>
    /// Phiên bản dùng <see cref="ReadOnlyMemory{T}"/> an toàn cho các phương thức <c>async</c>.
    /// </summary>
    /// <param name="frame">Khung dữ liệu thô nhận được.</param>
    /// <param name="slaveId">Địa chỉ nút PLC / Unit ID trích xuất.</param>
    /// <param name="subFunction">Mã hàm phụ trích xuất.</param>
    /// <param name="payload">Vùng dữ liệu bên trong.</param>
    /// <returns><c>true</c> nếu khung hợp lệ.</returns>
    bool TryUnwrap(ReadOnlyMemory<byte> frame, out byte slaveId, out byte subFunction, out ReadOnlyMemory<byte> payload);
}

/// <summary>
/// Bộ đóng gói khung <c>FC 0x64</c> chuẩn Modbus RTU / USB-CDC (kèm CRC-16).
/// </summary>
public sealed class RtuSecureWireFramer : ISecureWireFramer
{
    /// <summary>Instance dùng chung mặc định.</summary>
    public static readonly RtuSecureWireFramer Instance = new();

    /// <inheritdoc />
    public byte[] Wrap(byte slaveId, byte subFunction, ReadOnlySpan<byte> payload)
        => SecureWireCodec.WrapModbusFc64RtuFrame(slaveId, subFunction, payload);

    /// <inheritdoc />
    public bool TryUnwrap(ReadOnlySpan<byte> frame, out byte slaveId, out byte subFunction, out ReadOnlySpan<byte> payload)
        => SecureWireCodec.TryUnwrapModbusFc64RtuFrame(frame, out slaveId, out subFunction, out payload);

    /// <inheritdoc />
    public bool TryUnwrap(ReadOnlyMemory<byte> frame, out byte slaveId, out byte subFunction, out ReadOnlyMemory<byte> payload)
        => SecureWireCodec.TryUnwrapModbusFc64RtuFrame(frame, out slaveId, out subFunction, out payload);
}

/// <summary>
/// Bộ đóng gói khung <c>FC 0x64</c> chuẩn Modbus TCP (MBAP 7-byte Header, không có CRC-16).
/// </summary>
public sealed class TcpMbapSecureWireFramer : ISecureWireFramer
{
    private int _transactionId;

    /// <inheritdoc />
    public byte[] Wrap(byte slaveId, byte subFunction, ReadOnlySpan<byte> payload)
    {
        ushort txId = unchecked((ushort)Interlocked.Increment(ref _transactionId));
        return SecureWireCodec.WrapModbusFc64TcpFrame(txId, slaveId, subFunction, payload);
    }

    /// <inheritdoc />
    public bool TryUnwrap(ReadOnlySpan<byte> frame, out byte slaveId, out byte subFunction, out ReadOnlySpan<byte> payload)
        => SecureWireCodec.TryUnwrapModbusFc64TcpFrame(frame, out _, out slaveId, out subFunction, out payload);

    /// <inheritdoc />
    public bool TryUnwrap(ReadOnlyMemory<byte> frame, out byte slaveId, out byte subFunction, out ReadOnlyMemory<byte> payload)
        => SecureWireCodec.TryUnwrapModbusFc64TcpFrame(frame, out _, out slaveId, out subFunction, out payload);
}
