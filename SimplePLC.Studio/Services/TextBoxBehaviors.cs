using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Attached behaviors for WPF TextBox to provide smooth industrial UX:
/// - SelectAllOnFocus: Automatically highlights all text on click or tab so typing replaces the existing value immediately.
/// - CommitOnEnter: Pressing Enter commits the binding and moves focus away.
/// </summary>
public static class TextBoxBehaviors
{
    public static readonly DependencyProperty CommitOnEnterProperty =
        DependencyProperty.RegisterAttached(
            "CommitOnEnter",
            typeof(bool),
            typeof(TextBoxBehaviors),
            new UIPropertyMetadata(false, OnCommitOnEnterChanged));

    /// <summary>Gets whether pressing Enter in a single-line TextBox commits and clears focus.</summary>
    public static bool GetCommitOnEnter(DependencyObject obj) => (bool)obj.GetValue(CommitOnEnterProperty);

    /// <summary>Sets whether pressing Enter in a single-line TextBox commits and clears focus.</summary>
    public static void SetCommitOnEnter(DependencyObject obj, bool value) => obj.SetValue(CommitOnEnterProperty, value);

    public static readonly DependencyProperty SelectAllOnFocusProperty =
        DependencyProperty.RegisterAttached(
            "SelectAllOnFocus",
            typeof(bool),
            typeof(TextBoxBehaviors),
            new UIPropertyMetadata(false, OnSelectAllOnFocusChanged));

    public static bool GetSelectAllOnFocus(DependencyObject obj) => (bool)obj.GetValue(SelectAllOnFocusProperty);
    public static void SetSelectAllOnFocus(DependencyObject obj, bool value) => obj.SetValue(SelectAllOnFocusProperty, value);

    public static readonly DependencyProperty CommitOnLostFocusCommandProperty =
        DependencyProperty.RegisterAttached(
            "CommitOnLostFocusCommand",
            typeof(ICommand),
            typeof(TextBoxBehaviors),
            new UIPropertyMetadata(null, OnCommitOnLostFocusCommandChanged));

    public static ICommand? GetCommitOnLostFocusCommand(DependencyObject obj) => (ICommand?)obj.GetValue(CommitOnLostFocusCommandProperty);
    public static void SetCommitOnLostFocusCommand(DependencyObject obj, ICommand? value) => obj.SetValue(CommitOnLostFocusCommandProperty, value);

    public static readonly DependencyProperty CommitOnLostFocusParameterProperty =
        DependencyProperty.RegisterAttached(
            "CommitOnLostFocusParameter",
            typeof(object),
            typeof(TextBoxBehaviors),
            new UIPropertyMetadata(null));

    public static object? GetCommitOnLostFocusParameter(DependencyObject obj) => obj.GetValue(CommitOnLostFocusParameterProperty);
    public static void SetCommitOnLostFocusParameter(DependencyObject obj, object? value) => obj.SetValue(CommitOnLostFocusParameterProperty, value);

    private static readonly DependencyProperty InitialTextSnapshotProperty =
        DependencyProperty.RegisterAttached(
            "InitialTextSnapshot",
            typeof(string),
            typeof(TextBoxBehaviors),
            new UIPropertyMetadata(null));

    private static readonly DependencyProperty SuppressNextLostFocusCommitProperty =
        DependencyProperty.RegisterAttached(
            "SuppressNextLostFocusCommit",
            typeof(bool),
            typeof(TextBoxBehaviors),
            new UIPropertyMetadata(false));

    private static void RefreshKeyDownSubscription(TextBox textBox)
    {
        textBox.KeyDown -= OnKeyDown;
        if (GetCommitOnEnter(textBox) || GetSelectAllOnFocus(textBox) || GetCommitOnLostFocusCommand(textBox) != null)
        {
            textBox.KeyDown += OnKeyDown;
        }
    }

    private static void OnCommitOnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox textBox)
        {
            RefreshKeyDownSubscription(textBox);
        }
    }

    private static void OnCommitOnLostFocusCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox textBox)
        {
            textBox.LostFocus -= OnTextBoxLostFocus;
            if (e.NewValue is ICommand)
            {
                textBox.LostFocus += OnTextBoxLostFocus;
            }
            RefreshKeyDownSubscription(textBox);
        }
    }

    private static void OnTextBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            if ((bool)textBox.GetValue(SuppressNextLostFocusCommitProperty))
            {
                textBox.SetValue(SuppressNextLostFocusCommitProperty, false);
                return;
            }

            var cmd = GetCommitOnLostFocusCommand(textBox);
            var param = GetCommitOnLostFocusParameter(textBox);
            if (cmd != null && cmd.CanExecute(param))
            {
                cmd.Execute(param);
            }
        }
    }

    private static void OnSelectAllOnFocusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox textBox)
        {
            textBox.GotKeyboardFocus -= OnGotKeyboardFocus;
            textBox.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;

            if ((bool)e.NewValue)
            {
                textBox.GotKeyboardFocus += OnGotKeyboardFocus;
                textBox.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            }
            RefreshKeyDownSubscription(textBox);
        }
    }

    private static void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            textBox.SetValue(InitialTextSnapshotProperty, textBox.Text);
            textBox.SelectAll();
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox textBox && !textBox.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            textBox.Focus();
        }
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            if (e.Key == Key.Enter)
            {
                if (textBox.AcceptsReturn)
                {
                    return;
                }

                // Commit binding once (suppress duplicate LostFocus trigger from ClearFocus)
                var binding = textBox.GetBindingExpression(TextBox.TextProperty);
                binding?.UpdateSource();

                var cmd = GetCommitOnLostFocusCommand(textBox);
                var param = GetCommitOnLostFocusParameter(textBox);
                if (cmd != null && cmd.CanExecute(param))
                {
                    cmd.Execute(param);
                }

                textBox.SetValue(InitialTextSnapshotProperty, textBox.Text);
                textBox.SetValue(SuppressNextLostFocusCommitProperty, true);
                Keyboard.ClearFocus();
                textBox.SetValue(SuppressNextLostFocusCommitProperty, false);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                // Cancel edit - restore initial value before focus even under UpdateSourceTrigger=PropertyChanged
                var binding = textBox.GetBindingExpression(TextBox.TextProperty);
                if (textBox.GetValue(InitialTextSnapshotProperty) is string snapshot)
                {
                    textBox.Text = snapshot;
                    binding?.UpdateSource();
                }
                else
                {
                    binding?.UpdateTarget();
                }
                textBox.SetValue(SuppressNextLostFocusCommitProperty, true);
                Keyboard.ClearFocus();
                textBox.SetValue(SuppressNextLostFocusCommitProperty, false);
                e.Handled = true;
            }
        }
    }
}
