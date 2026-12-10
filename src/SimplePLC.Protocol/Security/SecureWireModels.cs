namespace SimplePLC.Protocol.Security;

/// <summary>
/// Mã trạng thái phản hồi từ lớp bảo mật của STM32 MCU (<c>SPLC_STATUS_*</c>).
/// </summary>
public enum SecureStatusCode : byte
{
    /// <summary>Bắt tay hoặc lệnh bảo mật thành công.</summary>
    Ok = 0x00,

    /// <summary>Vendor Token hoặc dữ liệu xác thực App không hợp lệ.</summary>
    InvalidToken = 0x01,

    /// <summary>Bộ tăng tốc mật mã (PKA/HASH) trên MCU đang bận.</summary>
    CryptoBusy = 0x02,

    /// <summary>Thiết bị có bật mật khẩu bảo vệ PLC; cần xác thực trước khi đọc/ghi logic.</summary>
    PasswordRequired = 0x03,

    /// <summary>Độ dài gói tin không hợp lệ hoặc vượt quá ngưỡng cho phép.</summary>
    BadLength = 0x04,

    /// <summary>Cổng giao tiếp đang bị khóa phạt (Penalty Lockout) do thử sai liên tiếp.</summary>
    LockedOut = 0x05,

    /// <summary>Tính năng chưa được hỗ trợ trên thiết bị (ví dụ lệnh mật khẩu ở Giai đoạn 1).</summary>
    NotSupported = 0x06
}

/// <summary>
/// Chứng chỉ thiết bị xuất xưởng 144 bytes ký bởi Offline Factory Root CA (<c>SPLC_DeviceCert_t</c>).
/// </summary>
/// <param name="Uid96Bit">Mã định danh phần cứng 96-bit của STM32 (12 bytes).</param>
/// <param name="HwRevision">Phiên bản phần cứng bo mạch (Little-Endian).</param>
/// <param name="CertFlags">Cờ phân loại model PLC (Little-Endian).</param>
/// <param name="DevicePublicKeyXY">Khóa công khai ECDSA P-256 độc bản của thiết bị (64 bytes Big-Endian).</param>
/// <param name="FactoryCaSignatureRS">Chữ ký ECDSA P-256 của Factory Root CA trên SHA256(bytes[0..79]) (64 bytes).</param>
public sealed record DeviceCertificate(
    byte[] Uid96Bit,
    ushort HwRevision,
    ushort CertFlags,
    byte[] DevicePublicKeyXY,
    byte[] FactoryCaSignatureRS);

/// <summary>
/// Gói tin yêu cầu bắt tay 92 bytes từ SynaptiX IDE (<c>SPLC_HandshakeReq_t</c>).
/// </summary>
/// <param name="ProtocolVersion">Phiên bản giao thức (0x02).</param>
/// <param name="AppPublicKeyXY">Khóa công khai Ephemeral ECDH P-256 của App (64 bytes).</param>
/// <param name="AppSalt">Salt ngẫu nhiên 16 bytes do App sinh ra.</param>
/// <param name="VendorToken">HMAC-SHA256 rút gọn 8 bytes xác thực App chính hãng.</param>
public sealed record HandshakeRequest(
    byte ProtocolVersion,
    byte[] AppPublicKeyXY,
    byte[] AppSalt,
    byte[] VendorToken);

/// <summary>
/// Gói tin phản hồi bắt tay 148 bytes từ STM32 MCU (<c>SPLC_HandshakeResp_t</c>).
/// </summary>
/// <param name="StatusCode">Mã trạng thái bắt tay từ MCU.</param>
/// <param name="McuHwRevision">Phiên bản phần cứng rút gọn của MCU.</param>
/// <param name="McuPublicKeyXY">Khóa công khai Ephemeral ECDH P-256 của MCU (64 bytes).</param>
/// <param name="McuSalt">Salt ngẫu nhiên 16 bytes từ TRNG của MCU.</param>
/// <param name="McuChallengeSignatureRS">Chữ ký ECDSA P-256 chứng minh sở hữu DevicePrivateKey (64 bytes).</param>
public sealed record HandshakeResponse(
    SecureStatusCode StatusCode,
    byte McuHwRevision,
    byte[] McuPublicKeyXY,
    byte[] McuSalt,
    byte[] McuChallengeSignatureRS);

/// <summary>
/// Tiêu đề khung vận chuyển dữ liệu mã hóa 16 bytes (<c>SPLC_SecureHeader_t</c>).
/// Được dùng làm AAD (Additional Authenticated Data) cho ChaCha20-Poly1305.
/// </summary>
/// <param name="PayloadLength">Độ dài phần ciphertext (bytes).</param>
/// <param name="SessionId">Mã định danh phiên ngẫu nhiên (32-bit).</param>
/// <param name="PacketCounter">Bộ đếm gói tin tăng dần đơn điệu (64-bit, chống Replay).</param>
public readonly record struct SecureFrameHeader(
    ushort PayloadLength,
    uint SessionId,
    ulong PacketCounter);
