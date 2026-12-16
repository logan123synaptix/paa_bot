using System.Windows;
using System.Windows.Media;
using SimplePLC.Application.Abstractions;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Studio.Views;

/// <summary>
/// Hộp thoại thiết lập, thay đổi hoặc xóa mật khẩu bảo vệ thiết bị bên trong Secure Tunnel (<c>SubCmd 0x11 / 0x12</c>).
/// </summary>
public partial class PlcSecurityConfigDialog : Window
{
    private readonly IDeviceSession _session;
    private readonly bool _isVietnamese;

    /// <summary>
    /// Khởi tạo hộp thoại quản lý mật khẩu thiết bị.
    /// </summary>
    /// <param name="session">Phiên kết nối thiết bị đang hoạt động.</param>
    /// <param name="isVietnamese">Cờ ngôn ngữ giao diện.</param>
    public PlcSecurityConfigDialog(IDeviceSession session, bool isVietnamese)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _isVietnamese = isVietnamese;

        InitializeComponent();
        Loaded += (_, _) => Controls.WindowChromeHelper.CenterOverMainWindow(this);
        ApplyLocalization();
        UpdateTunnelState();
    }

    private void ApplyLocalization()
    {
        if (!_isVietnamese)
        {
            return;
        }

        Title = "SynaptiX Security — Mật khẩu thiết bị";
        TitleText.Text = "Quản lý mật khẩu bảo vệ thiết bị";
        SubtitleText.Text = "Bảo vệ logic điều khiển và cấu hình thiết bị khỏi truy cập trái phép.";
        SetHeaderText.Text = "Đặt hoặc đổi mật khẩu thiết bị";
        NewPwdLabel.Text = "Mật khẩu mới";
        NewPasswordPlaceholder.Text = "Nhập mật khẩu mới";
        ConfirmPwdLabel.Text = "Xác nhận mật khẩu mới";
        ConfirmPasswordPlaceholder.Text = "Nhập lại mật khẩu mới";
        SetPasswordButton.Content = "Lưu mật khẩu";
        ClearHeaderText.Text = "Gỡ bỏ mật khẩu thiết bị";
        CurrentPwdLabel.Text = "Mật khẩu hiện tại";
        CurrentPasswordPlaceholder.Text = "Nhập mật khẩu hiện tại";
        ClearPasswordButton.Content = "Xóa mật khẩu";
        CloseButton.Content = "Đóng";
    }

    private void UpdateTunnelState()
    {
        bool active = _session.Security.IsSecureTunnelActive;
        NewPasswordInput.IsEnabled = active;
        ConfirmPasswordInput.IsEnabled = active;
        CurrentPasswordInput.IsEnabled = active;
        SetPasswordButton.IsEnabled = active;
        ClearPasswordButton.IsEnabled = active;

        if (active)
        {
            TunnelStatusText.Text = _isVietnamese
                ? "Kết nối bảo mật đang hoạt động. Sẵn sàng cấu hình mật khẩu thiết bị."
                : "Encrypted connection is active. Device password settings are ready.";
            TunnelStatusDot.Fill = (Brush)FindResource("SuccessBrush");
        }
        else
        {
            TunnelStatusText.Text = _isVietnamese
                ? "Kết nối hiện tại chưa bật bảo mật. Không thể cấu hình mật khẩu thiết bị."
                : "Encrypted connection is not active. Device password settings are unavailable.";
            TunnelStatusDot.Fill = (Brush)FindResource("WarningBrush");
        }
    }

    private void PasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        NewPasswordPlaceholder.Visibility = NewPasswordInput.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConfirmPasswordPlaceholder.Visibility = ConfirmPasswordInput.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CurrentPasswordPlaceholder.Visibility = CurrentPasswordInput.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void SetPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        string newPwd = NewPasswordInput.Password;
        string confirmPwd = ConfirmPasswordInput.Password;

        if (string.IsNullOrEmpty(newPwd))
        {
            ShowFeedback(
                _isVietnamese ? "Mật khẩu mới không được để trống." : "New password cannot be empty.",
                "DangerBrush");
            return;
        }

        if (!string.Equals(newPwd, confirmPwd, StringComparison.Ordinal))
        {
            ShowFeedback(
                _isVietnamese ? "Mật khẩu xác nhận không khớp." : "Confirmation password does not match.",
                "DangerBrush");
            return;
        }

        await ExecuteCommandAsync(
            () => _session.Security.SetPlcPasswordAsync(newPwd),
            _isVietnamese ? "Đã lưu mật khẩu thiết bị thành công." : "Device password committed to hardware.",
            clearInputs: true);
    }

    private async void ClearPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        string currentPwd = CurrentPasswordInput.Password;
        if (string.IsNullOrEmpty(currentPwd))
        {
            ShowFeedback(
                _isVietnamese ? "Vui lòng nhập mật khẩu hiện tại." : "Please enter the current password.",
                "DangerBrush");
            return;
        }

        await ExecuteCommandAsync(
            () => _session.Security.ClearPlcPasswordAsync(currentPwd),
            _isVietnamese ? "Đã xóa mật khẩu bảo vệ thiết bị." : "Device password cleared.",
            clearInputs: true);
    }

    private async Task ExecuteCommandAsync(
        Func<Task<SecureStatusCode>> operation,
        string successMessage,
        bool clearInputs)
    {
        SetPasswordButton.IsEnabled = false;
        ClearPasswordButton.IsEnabled = false;

        try
        {
            SecureStatusCode status = await operation();
            switch (status)
            {
                case SecureStatusCode.Ok:
                    if (clearInputs)
                    {
                        NewPasswordInput.Clear();
                        ConfirmPasswordInput.Clear();
                        CurrentPasswordInput.Clear();
                    }
                    ShowFeedback(successMessage, "SuccessBrush");
                    break;
                case SecureStatusCode.NotSupported:
                    ShowFeedback(
                        _isVietnamese
                            ? "Firmware hiện tại (Giai đoạn 1) chưa hỗ trợ lệnh mật khẩu thiết bị (mã 0x06)."
                            : "Current firmware (Phase 1) does not support device password commands (0x06).",
                        "WarningBrush");
                    break;
                case SecureStatusCode.LockedOut:
                    ShowFeedback(
                        _isVietnamese
                            ? "Thiết bị đang bị khóa tạm thời do thử sai nhiều lần."
                            : "Device is temporarily locked out due to repeated failures.",
                        "DangerBrush");
                    break;
                default:
                    ShowFeedback(
                        _isVietnamese
                            ? $"Thiết bị từ chối yêu cầu (Mã trạng thái: {status})."
                            : $"Device rejected request (Status: {status}).",
                        "DangerBrush");
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowFeedback(ex.Message, "DangerBrush");
        }
        finally
        {
            UpdateTunnelState();
        }
    }

    private void ShowFeedback(string message, string brushKey)
    {
        FeedbackText.Text = message;
        FeedbackText.Foreground = (Brush)FindResource(brushKey);
        FeedbackText.Visibility = Visibility.Visible;
    }

    private void ClearPasswordInputs()
    {
        NewPasswordInput.Clear();
        ConfirmPasswordInput.Clear();
        CurrentPasswordInput.Clear();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        ClearPasswordInputs();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        ClearPasswordInputs();
        base.OnClosed(e);
    }
}
