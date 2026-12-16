using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SimplePLC.Studio.Views;

/// <summary>
/// Hộp thoại nhập mật khẩu mở khóa PLC hoặc tệp dự án <c>.synx</c> được mã hóa.
/// Hỗ trợ song ngữ Việt/Anh, nút ẩn/hiện mật khẩu và hiển thị lỗi khi nhập sai.
/// </summary>
public partial class PlcPasswordDialog : Window
{
    private readonly bool _isVietnamese;
    private bool _isRevealed;

    /// <summary>
    /// Mật khẩu người dùng đã nhập (chỉ có giá trị khi <see cref="Window.DialogResult"/> là <c>true</c>).
    /// </summary>
    public string EnteredPassword { get; private set; } = string.Empty;

    /// <summary>
    /// Khởi tạo hộp thoại mật khẩu bảo mật.
    /// </summary>
    /// <param name="promptMessage">Thông điệp hướng dẫn hiển thị cho người dùng.</param>
    /// <param name="initialError">Thông báo lỗi từ lần thử trước (ví dụ sai mật khẩu), hoặc <c>null</c>.</param>
    /// <param name="isVietnamese">Cờ ngôn ngữ giao diện tiếng Việt.</param>
    public PlcPasswordDialog(string? promptMessage = null, string? initialError = null, bool isVietnamese = false)
    {
        _isVietnamese = isVietnamese;
        InitializeComponent();
        Loaded += (_, _) => Controls.WindowChromeHelper.CenterOverMainWindow(this);
        ApplyLocalization();

        if (!string.IsNullOrWhiteSpace(promptMessage))
        {
            PromptMessageText.Text = promptMessage;
        }

        if (!string.IsNullOrWhiteSpace(initialError))
        {
            ErrorText.Text = initialError;
            ErrorText.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void ApplyLocalization()
    {
        if (!_isVietnamese)
        {
            return;
        }

        Title = "SynaptiX Security — Mật khẩu truy cập thiết bị";
        TitleText.Text = "Bảo mật truy cập thiết bị";
        PromptMessageText.Text = "Nhập mật khẩu bảo mật để mở khóa thiết bị hoặc tệp dự án.";
        PasswordLabel.Text = "Mật khẩu";
        ToggleRevealButton.ToolTip = "Hiện / Ẩn mật khẩu";
        CancelButton.Content = "Hủy";
        UnlockButton.Content = "Mở khóa";
    }

    private string CurrentPasswordValue => _isRevealed ? PlainPasswordInput.Text : PasswordInput.Password;

    private static readonly Geometry EyeOpenGeometry = Geometry.Parse(
        "M1,12 C4,6 8,4 12,4 C16,4 20,6 23,12 C20,18 16,20 12,20 C8,20 4,18 1,12 Z M12,9 A3,3 0 1,0 12,15 A3,3 0 1,0 12,9 Z");

    private static readonly Geometry EyeOffGeometry = Geometry.Parse(
        "M1,12 C4,6 8,4 12,4 C16,4 20,6 23,12 C20,18 16,20 12,20 C8,20 4,18 1,12 Z M3,3 L21,21");

    private void ToggleRevealButton_Click(object sender, RoutedEventArgs e)
    {
        _isRevealed = !_isRevealed;
        if (_isRevealed)
        {
            PlainPasswordInput.Text = PasswordInput.Password;
            PasswordInput.Visibility = Visibility.Collapsed;
            PlainPasswordInput.Visibility = Visibility.Visible;
            RevealIconPath.Data = EyeOffGeometry;
            RevealIconPath.Stroke = (Brush)FindResource("PrimaryBrush");
            PlainPasswordInput.Focus();
            PlainPasswordInput.CaretIndex = PlainPasswordInput.Text.Length;
        }
        else
        {
            PasswordInput.Password = PlainPasswordInput.Text;
            PlainPasswordInput.Visibility = Visibility.Collapsed;
            PasswordInput.Visibility = Visibility.Visible;
            RevealIconPath.Data = EyeOpenGeometry;
            RevealIconPath.Stroke = (Brush)FindResource("TextSecondaryBrush");
            PasswordInput.Focus();
        }
    }

    private void UnlockButton_Click(object sender, RoutedEventArgs e)
    {
        string password = CurrentPasswordValue;
        if (string.IsNullOrEmpty(password))
        {
            ErrorText.Text = _isVietnamese
                ? "Mật khẩu không được để trống."
                : "Password cannot be empty.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        EnteredPassword = password;
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void PasswordInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            UnlockButton_Click(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelButton_Click(sender, e);
        }
    }
}
