namespace SimplePLC.Studio.Services;

using System;
using System.Linq;
using System.Windows;
using SimplePLC.Application.Abstractions;
using SimplePLC.Studio.ViewModels;
using SimplePLC.Studio.Views;

/// <summary>
/// Triển khai <see cref="IDialogService"/> trên nền WPF Desktop, tập trung toàn bộ việc khởi tạo Window/MessageBox tại lớp UI Service.
/// </summary>
public sealed class WpfDialogService : IDialogService
{
    /// <inheritdoc />
    public bool? ShowDialog<TViewModel>(TViewModel viewModel, bool preferActiveWindowOwner = false) where TViewModel : class
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        Window dialog = viewModel switch
        {
            DirectWriteConfigDialogViewModel vm => new DirectWriteConfigDialogView(vm),
            HttpClientConfigDialogViewModel vm => new HttpClientConfigDialogView(vm),
            TcpClientConfigDialogViewModel vm => new TcpClientConfigDialogView(vm),
            MqttConfigDialogViewModel vm => new MqttConfigDialogView(vm),
            MqttSubConfigDialogViewModel vm => new MqttSubConfigDialogView(vm),
            ModbusPortConfigViewModel vm => new ModbusPortConfigDialogView(vm),
            ModbusReadConfigDialogViewModel vm => new ModbusReadConfigDialogView(vm),
            ModbusWriteConfigDialogViewModel vm => new ModbusWriteConfigDialogView(vm),
            MathConfigDialogViewModel vm => new MathConfigDialogView(vm),
            DeviceInfoViewModel vm => new DeviceInfoDialogView(vm),
            MqttBrokerConfigViewModel vm => new MqttBrokerConfigDialogView(vm),
            DtuGatewayStudioViewModel vm => new DtuGatewayConfigDialogView(vm),
            WifiConfigViewModel vm => new WifiConfigDialogView(vm),
            NewProjectViewModel vm => new NewProjectDialogView(vm),
            RtcSyncViewModel vm => new RtcSyncDialogView(vm),
            _ => throw new NotSupportedException($"No WPF dialog view is registered for ViewModel type '{viewModel.GetType().FullName}'.")
        };

        if (viewModel is not RtcSyncViewModel)
        {
            AssignOwnerIfAvailable(dialog, preferActiveWindowOwner);
        }
        return dialog.ShowDialog();
    }

    /// <inheritdoc />
    public bool? ShowUpdateDialog(UpdateInfo info, AppUpdateService updateService)
    {
        var dialog = new UpdateDialogView(info, updateService);
        AssignOwnerIfAvailable(dialog, preferActiveWindowOwner: false);
        return dialog.ShowDialog();
    }

    /// <inheritdoc />
    public string? PromptPlcPassword(string promptMessage, string? initialError, bool isVietnamese)
    {
        var dlg = new PlcPasswordDialog(promptMessage, initialError, isVietnamese);
        AssignOwnerIfAvailable(dlg, preferActiveWindowOwner: false);
        return dlg.ShowDialog() == true ? dlg.EnteredPassword : null;
    }

    /// <inheritdoc />
    public bool? ShowPlcSecurityConfigDialog(IDeviceSession session, bool isVietnamese)
    {
        var dialog = new PlcSecurityConfigDialog(session, isVietnamese);
        AssignOwnerIfAvailable(dialog, preferActiveWindowOwner: false);
        return dialog.ShowDialog();
    }

    /// <inheritdoc />
    public DialogOutcome ShowMessage(
        string message,
        string caption,
        DialogButtons buttons = DialogButtons.Ok,
        DialogIcon icon = DialogIcon.Information)
    {
        var wpfButtons = buttons switch
        {
            DialogButtons.Ok => MessageBoxButton.OK,
            DialogButtons.OkCancel => MessageBoxButton.OKCancel,
            DialogButtons.YesNo => MessageBoxButton.YesNo,
            DialogButtons.YesNoCancel => MessageBoxButton.YesNoCancel,
            _ => MessageBoxButton.OK
        };

        var wpfIcon = icon switch
        {
            DialogIcon.Information => MessageBoxImage.Information,
            DialogIcon.Warning => MessageBoxImage.Warning,
            DialogIcon.Error => MessageBoxImage.Error,
            DialogIcon.Question => MessageBoxImage.Question,
            _ => MessageBoxImage.None
        };

        var owner = System.Windows.Application.Current?.MainWindow;
        MessageBoxResult result = owner != null && owner.IsLoaded && owner.IsVisible
            ? MessageBox.Show(owner, message, caption, wpfButtons, wpfIcon)
            : MessageBox.Show(message, caption, wpfButtons, wpfIcon);

        return result switch
        {
            MessageBoxResult.OK => DialogOutcome.Ok,
            MessageBoxResult.Cancel => DialogOutcome.Cancel,
            MessageBoxResult.Yes => DialogOutcome.Yes,
            MessageBoxResult.No => DialogOutcome.No,
            _ => DialogOutcome.None
        };
    }

    private static void AssignOwnerIfAvailable(Window dialog, bool preferActiveWindowOwner)
    {
        var app = System.Windows.Application.Current;
        if (app == null) return;

        Window? owner = preferActiveWindowOwner
            ? app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && !ReferenceEquals(w, dialog))
            : null;
        owner ??= app.MainWindow;

        if (owner != null && !ReferenceEquals(owner, dialog) && owner.IsLoaded)
        {
            dialog.Owner = owner;
        }
    }
}
