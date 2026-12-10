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
                string crashPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SynaptiX_crash.log");
                System.IO.File.WriteAllText(crashPath, ev.Exception.ToString());
                MessageBox.Show(ev.Exception.Message, "SimplePLC Studio Crash");
            }
            catch { /* ARCH_ALLOW_SWALLOW: Best-effort crash log during unhandled exception */ }
            ev.Handled = true;
            Shutdown(1);
        };
    }
}
