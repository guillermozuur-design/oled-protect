using OledProtect.Infrastructure.Hosting;
using System.Windows;

namespace OledProtect
{
    // Deliberately thin: every lifecycle decision lives in ApplicationBootstrapper.
    public partial class App : Application
    {
        private ApplicationBootstrapper? _host;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Shutdown, restart or sign-out (WM_QUERYENDSESSION): Oogrust off and the monitors restored while Windows
            // still waits for us. Sleep/standby does not raise this, so it leaves Oogrust alone (rule 27).
            SessionEnding += (_, _) => _host?.ShutdownApp(QuitReason.SessionEnding);

            _host = new ApplicationBootstrapper(e.Args);
            _host.Initialize();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_host is { } host)
            {
                host.ShutdownApp(QuitReason.AppExit);
                host.Dispose();
            }

            base.OnExit(e);
        }
    }
}
