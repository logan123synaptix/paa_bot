using System.Windows;
using System.Windows.Input;

namespace SimplePLC.Studio.Views;

/// <summary>
/// Hộp thoại nhập mật khẩu mở khóa PLC hoặc tệp dự án <c>.synx</c> được mã hóa.
/// </summary>
public partial class PlcPasswordDialog : Window
{
    /// <summary>
    /// Mật khẩu người dùng đã nhập (chỉ có giá trị khi <see cref="Window.DialogResult"/> là <c>true</c>).
    /// </summary>
    public string EnteredPassword { get; private set; } = string.Empty;

    /// <summary>
    /// Khởi tạo hộp thoại mật khẩu bảo mật.
    /// </summary>
    /// <param name="promptMessage">Thông điệp hướng dẫn hiển thị cho người dùng.</param>
    public PlcPasswordDialog(string? promptMessage = null)
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(promptMessage))
        {
            PromptMessageText.Text = promptMessage;
        }

        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void UnlockButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(PasswordInput.Password))
        {
            ErrorText.Text = "Password cannot be empty.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        EnteredPassword = PasswordInput.Password;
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
            UnlockButton_Click(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            CancelButton_Click(sender, e);
        }
    }
}
