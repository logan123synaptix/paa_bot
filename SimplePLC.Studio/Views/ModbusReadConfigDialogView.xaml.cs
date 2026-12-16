using System.Windows;
using SimplePLC.Studio.ViewModels;

namespace SimplePLC.Studio.Views;

public partial class ModbusReadConfigDialogView : Window
{
    public ModbusReadConfigDialogView(ModbusReadConfigDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ModbusReadConfigDialogViewModel vm)
        {
            if (!vm.TryApply()) return;
            DialogResult = true;
        }
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ModbusReadConfigDialogViewModel vm)
        {
            vm.RollbackIfCancelled();
        }
        DialogResult = false;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (DialogResult != true && DataContext is ModbusReadConfigDialogViewModel vm)
        {
            vm.RollbackIfCancelled();
        }
        base.OnClosing(e);
    }
}
