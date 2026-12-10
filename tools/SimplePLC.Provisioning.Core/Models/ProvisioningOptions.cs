namespace SimplePLC.Provisioning.Core.Models;

/// <summary>
/// Tùy chọn đầu vào để tạo phân vùng bảo mật 256 bytes cho một mạch PLC.
/// </summary>
/// <param name="Uid96Bit">Mã định danh phần cứng 96-bit (12 bytes).</param>
/// <param name="HwRevision">Phiên bản phần cứng bo mạch (mặc định <c>0x0200</c>).</param>
/// <param name="CertFlags">Cờ phân loại model thiết bị (mặc định <c>0x0001</c>).</param>
/// <param name="StrictSecurityEnforced">Nếu <c>true</c>, bật chế độ Silent Drop (tắt Dual-Mode plaintext).</param>
public sealed record ProvisioningOptions(
    byte[] Uid96Bit,
    ushort HwRevision = 0x0200,
    ushort CertFlags = 0x0001,
    bool StrictSecurityEnforced = false);

/// <summary>
/// Bản ghi nhật ký nạp xưởng (Audit Log). Tuyệt đối không chứa <c>device_privkey</c>.
/// </summary>
/// <param name="TimestampUtc">Thời điểm nạp xưởng theo chuẩn UTC.</param>
/// <param name="McuProfile">Tên hồ sơ MCU đã nạp.</param>
/// <param name="UidHex">Mã UID 96-bit dạng Hex.</param>
/// <param name="DevicePublicKeyHex">Khóa công khai ECDSA P-256 (64 bytes Hex) của thiết bị.</param>
/// <param name="HwRevision">Phiên bản phần cứng.</param>
/// <param name="CertFlags">Cờ model thiết bị.</param>
/// <param name="StrictSecurityEnforced">Trạng thái khóa cứng bảo mật.</param>
/// <param name="FatPassed">Kết quả kiểm tra kết nối thử nghiệm sau nạp (FAT).</param>
/// <param name="ChipLocked">Trạng thái đã khóa <c>PRODUCT_STATE</c> hay chưa.</param>
public sealed record ProvisioningAuditRecord(
    DateTimeOffset TimestampUtc,
    string McuProfile,
    string UidHex,
    string DevicePublicKeyHex,
    ushort HwRevision,
    ushort CertFlags,
    bool StrictSecurityEnforced,
    bool FatPassed,
    bool ChipLocked);

/// <summary>
/// Kết quả kiểm tra xác thực ngược phân vùng Flash bảo mật 256 bytes.
/// </summary>
/// <param name="IsValid">Cho biết khối 256 bytes hợp lệ toàn diện (Magic, CRC-32, chữ ký Root CA).</param>
/// <param name="Error">Thông điệp lỗi chi tiết nếu không hợp lệ.</param>
/// <param name="StrictSecurityEnforced">Cờ bảo mật trích xuất từ byte <c>0x04</c>.</param>
/// <param name="Uid96Bit">Mã UID 96-bit trích xuất từ chứng chỉ.</param>
/// <param name="HwRevision">Phiên bản phần cứng trích xuất.</param>
/// <param name="CertFlags">Cờ model thiết bị trích xuất.</param>
public sealed record PartitionVerificationResult(
    bool IsValid,
    string? Error,
    bool StrictSecurityEnforced,
    byte[] Uid96Bit,
    ushort HwRevision,
    ushort CertFlags);
