namespace SimplePLC.Studio.Services;

using SimplePLC.Application.Abstractions;

/// <summary>
/// Các nút lựa chọn hiển thị trong hộp thoại thông báo.
/// </summary>
public enum DialogButtons
{
    Ok,
    OkCancel,
    YesNo,
    YesNoCancel
}

/// <summary>
/// Biểu tượng ngữ nghĩa của hộp thoại thông báo.
/// </summary>
public enum DialogIcon
{
    None,
    Information,
    Warning,
    Error,
    Question
}

/// <summary>
/// Kết quả người dùng chọn từ hộp thoại thông báo.
/// </summary>
public enum DialogOutcome
{
    None,
    Ok,
    Cancel,
    Yes,
    No
}

/// <summary>
/// Dịch vụ hộp thoại trừu tượng hóa lớp View/Window cho các ViewModel (MVVM decoupling),
/// cho phép test ViewModel hoàn toàn headless và thay thế triển khai UI thống nhất.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Hiển thị hộp thoại modal tương ứng với <typeparamref name="TViewModel"/>.
    /// </summary>
    /// <typeparam name="TViewModel">Kiểu ViewModel của hộp thoại.</typeparam>
    /// <param name="viewModel">Thể hiện ViewModel truyền làm DataContext.</param>
    /// <param name="preferActiveWindowOwner">Ưu tiên gán Owner là cửa sổ đang active thay vì MainWindow.</param>
    /// <returns>Kết quả DialogResult (true/false/null).</returns>
    bool? ShowDialog<TViewModel>(TViewModel viewModel, bool preferActiveWindowOwner = false) where TViewModel : class;

    /// <summary>
    /// Hiển thị hộp thoại thông báo cập nhật ứng dụng.
    /// </summary>
    /// <param name="info">Thông tin bản cập nhật.</param>
    /// <param name="updateService">Dịch vụ cập nhật.</param>
    /// <returns>Kết quả DialogResult.</returns>
    bool? ShowUpdateDialog(UpdateInfo info, AppUpdateService updateService);

    /// <summary>
    /// Hiển thị hộp thoại nhập mật khẩu bảo vệ PLC và trả về mật khẩu nếu người dùng xác nhận, ngược lại null.
    /// </summary>
    /// <param name="promptMessage">Thông điệp hướng dẫn.</param>
    /// <param name="initialError">Thông báo lỗi ban đầu nếu có.</param>
    /// <param name="isVietnamese">Ngôn ngữ hiển thị.</param>
    /// <returns>Chuỗi mật khẩu đã nhập hoặc null nếu hủy.</returns>
    string? PromptPlcPassword(string promptMessage, string? initialError, bool isVietnamese);

    /// <summary>
    /// Hiển thị hộp thoại cấu hình bảo mật PLC.
    /// </summary>
    /// <param name="session">Phiên đường hầm bảo mật đang kết nối.</param>
    /// <param name="isVietnamese">Ngôn ngữ hiển thị.</param>
    /// <returns>Kết quả DialogResult.</returns>
    bool? ShowPlcSecurityConfigDialog(IDeviceSession session, bool isVietnamese);

    /// <summary>
    /// Hiển thị hộp thoại thông báo/xác nhận chuẩn.
    /// </summary>
    /// <param name="message">Nội dung thông báo.</param>
    /// <param name="caption">Tiêu đề hộp thoại.</param>
    /// <param name="buttons">Bộ nút lựa chọn.</param>
    /// <param name="icon">Biểu tượng trạng thái.</param>
    /// <returns>Kết quả người dùng chọn.</returns>
    DialogOutcome ShowMessage(
        string message,
        string caption,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Information);
}
