using System.Text.Json;

namespace SimplePLC.Provisioning.Core.Models;

/// <summary>
/// Hồ sơ cấu hình bộ nhớ và cơ chế bảo vệ phần cứng cho từng dòng vi điều khiển STM32.
/// </summary>
/// <param name="Name">Tên định danh hồ sơ MCU (ví dụ <c>stm32h523ccu6</c>).</param>
/// <param name="UidBaseAddress">Địa chỉ thanh ghi 96-bit Unique ID (<c>UID_BASE</c>).</param>
/// <param name="SecurityPartitionAddress">Địa chỉ đầu sector chứa khối bảo mật 256 bytes.</param>
/// <param name="SectorSize">Kích thước một sector Flash (bytes).</param>
/// <param name="WriteProtectSectorSpec">Tham số sector bảo vệ ghi cho <c>STM32_Programmer_CLI</c> (ví dụ <c>25</c>).</param>
/// <param name="UsesProductState">Nếu <c>true</c>, chip dùng cơ chế <c>PRODUCT_STATE</c> (STM32H5) thay cho RDP truyền thống.</param>
public sealed record McuProvisioningProfile(
    string Name,
    uint UidBaseAddress,
    uint SecurityPartitionAddress,
    int SectorSize,
    string WriteProtectSectorSpec,
    bool UsesProductState)
{
    /// <summary>
    /// Hồ sơ mặc định cho vi điều khiển STM32H523CCU6 (<c>non_os</c>, sector 8 KB tại <c>0x08032000</c>).
    /// </summary>
    public static McuProvisioningProfile Stm32H523Ccu6 { get; } = new(
        Name: "stm32h523ccu6",
        UidBaseAddress: 0x08FFF800u,
        SecurityPartitionAddress: 0x08032000u,
        SectorSize: 8192,
        WriteProtectSectorSpec: "25",
        UsesProductState: true);

    /// <summary>
    /// Nạp hồ sơ MCU từ tệp JSON.
    /// </summary>
    /// <param name="jsonPath">Đường dẫn tệp JSON cấu hình MCU.</param>
    /// <returns>Đối tượng <see cref="McuProvisioningProfile"/> đã phân tích.</returns>
    public static McuProvisioningProfile LoadFromFile(string jsonPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonPath);
        string json = File.ReadAllText(jsonPath);
        return JsonSerializer.Deserialize<McuProvisioningProfile>(json)
               ?? throw new InvalidDataException($"Invalid MCU profile JSON: {jsonPath}");
    }
}
