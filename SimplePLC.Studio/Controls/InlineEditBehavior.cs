using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimplePLC.Studio.Controls;

/// <summary>
/// Attached behavior hỗ trợ chỉnh sửa văn bản tại chỗ (Inline Edit) chuẩn FSM:
/// tự động focus &amp; bôi đen khi hiện TextBox, commit khi LostFocus hoặc Enter, và cancel khi Esc.
/// </summary>
public static class InlineEditBehavior
{
    /// <summary>
    /// Lệnh thực thi khi xác nhận lưu (Enter hoặc LostFocus).
    /// </summary>
    public static readonly DependencyProperty CommitCommandProperty =
        DependencyProperty.RegisterAttached(
            "CommitCommand",
            typeof(ICommand),
            typeof(InlineEditBehavior),
            new PropertyMetadata(null, OnCommitCommandChanged));

    /// <summary>
    /// Lệnh thực thi khi hủy chỉnh sửa (Escape).
    /// </summary>
    public static readonly DependencyProperty CancelCommandProperty =
        DependencyProperty.RegisterAttached(
            "CancelCommand",
            typeof(ICommand),
            typeof(InlineEditBehavior),
            new PropertyMetadata(null));

    /// <summary>
    /// Cho phép phím Enter xuống dòng thay vì commit (dùng cho hộp Comment nhiều dòng; Ctrl+Enter vẫn commit).
    /// </summary>
    public static readonly DependencyProperty AllowMultilineEnterProperty =
        DependencyProperty.RegisterAttached(
            "AllowMultilineEnter",
            typeof(bool),
            typeof(InlineEditBehavior),
            new PropertyMetadata(false));

    public static ICommand? GetCommitCommand(DependencyObject obj) => (ICommand?)obj.GetValue(CommitCommandProperty);
    public static void SetCommitCommand(DependencyObject obj, ICommand? value) => obj.SetValue(CommitCommandProperty, value);

    public static ICommand? GetCancelCommand(DependencyObject obj) => (ICommand?)obj.GetValue(CancelCommandProperty);
    public static void SetCancelCommand(DependencyObject obj, ICommand? value) => obj.SetValue(CancelCommandProperty, value);

    public static bool GetAllowMultilineEnter(DependencyObject obj) => (bool)obj.GetValue(AllowMultilineEnterProperty);
    public static void SetAllowMultilineEnter(DependencyObject obj, bool value) => obj.SetValue(AllowMultilineEnterProperty, value);

    private static void OnCommitCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;

        tb.LostFocus -= OnTextBoxLostFocus;
        tb.KeyDown -= OnTextBoxKeyDown;
        tb.IsVisibleChanged -= OnTextBoxIsVisibleChanged;

        if (e.NewValue != null)
        {
            tb.LostFocus += OnTextBoxLostFocus;
            tb.KeyDown += OnTextBoxKeyDown;
            tb.IsVisibleChanged += OnTextBoxIsVisibleChanged;
        }
    }

    private static void OnTextBoxIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox tb && tb.IsVisible)
        {
            tb.Dispatcher.BeginInvoke(() =>
            {
                tb.Focus();
                tb.SelectAll();
            });
        }
    }

    private static void OnTextBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            var cmd = GetCommitCommand(tb);
            if (cmd?.CanExecute(null) == true)
            {
                cmd.Execute(null);
            }
        }
    }

    private static void OnTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;

        if (e.Key == Key.Escape)
        {
            var cancelCmd = GetCancelCommand(tb);
            if (cancelCmd?.CanExecute(null) == true)
            {
                cancelCmd.Execute(null);
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Enter)
        {
            bool multiline = GetAllowMultilineEnter(tb);
            if (!multiline || (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                var commitCmd = GetCommitCommand(tb);
                if (commitCmd?.CanExecute(null) == true)
                {
                    commitCmd.Execute(null);
                    e.Handled = true;
                }
            }
        }
    }
}
