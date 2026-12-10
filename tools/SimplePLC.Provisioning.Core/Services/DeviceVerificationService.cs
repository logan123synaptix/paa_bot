using System.Diagnostics;
using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Sessions;

namespace SimplePLC.Provisioning.Core.Services;

/// <summary>
/// Kết quả kiểm tra thiết bị thực tế và đo thời gian bắt tay bảo mật.
/// </summary>
/// <param name="IsSuccess">Cho biết bắt tay và xác thực chứng chỉ thành công hay không.</param>
/// <param name="ElapsedMs">Tổng thời gian kết nối + bắt tay đo được (ms).</param>
/// <param name="DeviceClass">Loại thiết bị đọc được từ Descriptor.</param>
/// <param name="FirmwareVersion">Phiên bản Firmware đọc được.</param>
/// <param name="ErrorMessage">Thông báo lỗi nếu thất bại.</param>
public sealed record DeviceVerificationReport(
    bool IsSuccess,
    long ElapsedMs,
    string DeviceClass,
    string FirmwareVersion,
    string? ErrorMessage);

/// <summary>
/// Dịch vụ kết nối trực tiếp tới mạch thật qua Modbus TCP hoặc USB-CDC để kiểm chứng khóa và đo thời gian Handshake.
/// </summary>
public sealed class DeviceVerificationService
{
    private readonly IDeviceConnectionFactory _connectionFactory;

    /// <summary>
    /// Khởi tạo <see cref="DeviceVerificationService"/>.
    /// </summary>
    /// <param name="connectionFactory">Nhà máy kết nối thiết bị (tùy chọn cho kiểm thử).</param>
    public DeviceVerificationService(IDeviceConnectionFactory? connectionFactory = null)
    {
        _connectionFactory = connectionFactory ?? new DeviceConnectionFactory();
    }

    /// <summary>
    /// Thực hiện kết nối, xác thực Root CA, bắt tay ECDH/ECDSA và đo thời gian thực thi (ms).
    /// </summary>
    public async Task<DeviceVerificationReport> VerifyAsync(
        DeviceEndpoint endpoint,
        byte slaveId = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var sw = Stopwatch.StartNew();
        try
        {
            DeviceConnectionResult result = await _connectionFactory.ConnectAsync(endpoint, slaveId, cancellationToken).ConfigureAwait(false);
            sw.Stop();

            if (!result.IsSuccess || result.Session is null)
            {
                return new DeviceVerificationReport(false, sw.ElapsedMilliseconds, string.Empty, string.Empty, "Handshake or authentication failed.");
            }

            await using var session = result.Session;
            var d = session.Descriptor;
            string fw = $"{d.FwVersionMajor}.{d.FwVersionMinor}.{d.FwVersionPatch}";
            return new DeviceVerificationReport(true, sw.ElapsedMilliseconds, d.DeviceClass.ToString(), fw, null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DeviceVerificationReport(false, sw.ElapsedMilliseconds, string.Empty, string.Empty, ex.Message);
        }
    }
}
