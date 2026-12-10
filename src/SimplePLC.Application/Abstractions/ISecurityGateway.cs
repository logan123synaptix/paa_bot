using SimplePLC.Protocol.Security;

namespace SimplePLC.Application.Abstractions;

/// <summary>
/// Cổng giao tiếp quản lý bảo mật và mật khẩu PLC bên trong Secure Tunnel (<c>SubCmd 0x10..0x12</c>).
/// </summary>
public interface ISecurityGateway
{
    /// <summary>
    /// Cho biết phiên hiện tại có đang chạy trên đường hầm bảo mật <c>FC 0x64</c> hay không.
    /// </summary>
    bool IsSecureTunnelActive { get; }

    /// <summary>
    /// Thiết lập hoặc thay đổi mật khẩu bảo vệ PLC (<c>SubCmd 0x11 — AUTH_SET_PWD</c>).
    /// </summary>
    /// <param name="newPassword">Mật khẩu mới cần thiết lập.</param>
    /// <param name="cancellationToken">Token hủy tác vụ.</param>
    /// <returns>Mã trạng thái phản hồi từ MCU (<see cref="SecureStatusCode"/>).</returns>
    Task<SecureStatusCode> SetPlcPasswordAsync(string newPassword, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gỡ bỏ mật khẩu bảo vệ PLC (<c>SubCmd 0x12 — AUTH_CLEAR_PWD</c>).
    /// </summary>
    /// <param name="currentPassword">Mật khẩu hiện tại để xác thực quyền xóa.</param>
    /// <param name="cancellationToken">Token hủy tác vụ.</param>
    /// <returns>Mã trạng thái phản hồi từ MCU (<see cref="SecureStatusCode"/>).</returns>
    Task<SecureStatusCode> ClearPlcPasswordAsync(string currentPassword, CancellationToken cancellationToken = default);
}
