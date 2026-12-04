using System.Diagnostics;
using System.Windows;
using SimplePLC.Infrastructure.Security;

namespace SimplePLC.Studio;

public partial class App : System.Windows.Application
{
    private bool _isCrashing;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

#if !DEBUG
        if (!NativeSecureChannelProvider.VerifyAppIntegrity(allowDebugger: false))
        {
            if (Environment.GetEnvironmentVariable("SPLC_NO_POPUP") != "1")
            {
                MessageBox.Show(
                    "Security integrity check failed: SimplePLC.NativeSecurity.dll is missing, modified, or a debugger is attached.",
                    "SynaptiX Security",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            Shutdown(1);
            return;
        }
#else
        _ = NativeSecureChannelProvider.VerifyAppIntegrity(allowDebugger: Debugger.IsAttached);
#endif
        this.DispatcherUnhandledException += (s, ev) => 
        {
            if (_isCrashing) return;
            _isCrashing = true;
            try
            {
                System.IO.File.WriteAllText("crash.log", ev.Exception.ToString());
                MessageBox.Show(ev.Exception.Message, "SimplePLC Studio Crash");
            }
            catch { }
            ev.Handled = true;
            Shutdown(1);
        };
    }
}
