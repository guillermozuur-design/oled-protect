using Microsoft.Extensions.DependencyInjection;
using OledProtect.Features.EyeComfort;
using OledProtect.Features.TaskbarDim;
using OledProtect.Features.TvSwitch;
using OledProtect.Infrastructure.Helpers;
using OledProtect.Infrastructure.Hosting.Interfaces;
using OledProtect.Infrastructure.Runtime;
using OledProtect.Infrastructure.Runtime.Interfaces;
using OledProtect.Storage;
using OledProtect.Storage.Interfaces;
using OledProtect.UI.Services;
using OledProtect.UI.Services.Interfaces;
using Serilog;

namespace OledProtect.Infrastructure.Hosting
{
    // The whole lifetime of the tray app in one place; App.xaml.cs just calls in. Starting is a table of
    // stages run top to bottom, each of which may end the start-up (bad storage folder, second copy).
    public sealed class ApplicationBootstrapper(string[] args) : IDisposable
    {
        private const string AppTitle = "OLED Protect";

        private static readonly string ParagraphBreak = Environment.NewLine + Environment.NewLine;

        private readonly ApplicationOptions _options = CommandLineHelper.ParseArguments(args);

        // Not taken from DI: these must work before the container is built and after it is disposed.
        private readonly IApplicationShutdown _process = new ApplicationShutdown();
        private readonly IDispatcher _ui = new ApplicationDispatcher();

        private IStorageRoot? _root;
        private IApplicationInstanceManager? _gate;
        private IServiceProvider? _services;
        private IApplicationOrchestrator? _engine;
        private IMainWindowService? _mainWindow;
        private IUnsavedSettingsService? _pendingEdits;
        private ITrayIconService? _trayIcon;
        private TvSwitcher? _tvSwitcher;
        private IEyeComfortService? _eyeComfort;
        private int _stopping;

        public void Initialize()
        {
            Func<bool>[] stages =
            [
                OpenStorageFolder,
                Continue(() => LoggingConfigurator.Configure(_root!.DirectoryPath)),
                Continue(StartupHelper.TakeOverFormerEntry), // autostart entry of the former name
                ClaimSingleInstance,
                Continue(StartupHelper.MoveRunValueToTask), // autostart: Run value -> logon task (rule 28)
                Continue(() => _services = ServiceConfigurator.ConfigureServices(_options, _root!)),
                // Oogrust is created first: that already tells the brightness schedule to keep away while it is on.
                Continue(() => _eyeComfort = Resolve<IEyeComfortService>()),
                Continue(() => (_engine = Resolve<IApplicationOrchestrator>()).Start()),
                Continue(() => _eyeComfort!.Start()), // Oogrust off after a start, unless inside its on-times
                Continue(() => (_mainWindow = Resolve<IMainWindowService>()).SetupMainWindow()),
                Continue(AttachTrayIcon),
                Continue(() => Resolve<TaskbarDimmer>().Start()), // does nothing while the option is off
                Continue(() => (_tvSwitcher = Resolve<TvSwitcher>()).Start()), // watches which screens are there
                Continue(() => _gate!.SetShowMainWindowAction(BringUpMainWindow)),
            ];

            foreach (var stage in stages)
            {
                if (!stage())
                    break;
            }
        }

        // Safe to call more than once: tray exit, session end and OnExit can all arrive; the first one decides.
        // Every one of them switches Oogrust off and gives the screens their normal colour back (Oogrust rule 23).
        // Sleep/standby and screens powering off never come here (rule 27).
        public void ShutdownApp(QuitReason reason)
        {
            if (Interlocked.Exchange(ref _stopping, 1) == 1)
                return;

            Log.Information("Quitting ({Reason}).", reason);
            _mainWindow?.PrepareForShutdown();
            BringScreensBack(QuitPlan.For(reason));
            ReleaseShell();

            Log.Information("OLED Protect has exited.");
            Log.CloseAndFlush();
            _process.Shutdown();
        }

        public void Dispose()
        {
            ReleaseShell();
            (_services as IDisposable)?.Dispose();
        }

        private static Func<bool> Continue(Action stage) => () =>
        {
            stage();
            return true;
        };

        private T Resolve<T>() where T : notnull => _services!.GetRequiredService<T>();

        // Runs before logging exists (the log file lives in this folder), so trouble goes straight to a dialog.
        private bool OpenStorageFolder()
        {
            var disk = new FileSystem();
            var root = new StorageRoot(disk, BuildMode.IsPortable);

            if (!new StorageRootPreparer(disk, root).TryPrepare(out string? reason))
            {
                string advice = BuildMode.IsPortable
                    ? "Verplaats de map van OLED Protect naar een plek met schrijfrechten, zoals Documenten, en open het programma daarna opnieuw."
                    : "Kijk of je Windows-profiel (de map AppData) beschikbaar is en open OLED Protect daarna opnieuw.";

                new MessageBoxDialogService(new MainWindowAccessor()).ShowError(reason + ParagraphBreak + advice, AppTitle);
                _process.Shutdown();
                return false;
            }

            _root = root;
            return true;
        }

        private bool ClaimSingleInstance()
        {
            bool wake = ApplicationInstanceManager.WakesRunningCopy(_options.StartHidden);
            _gate = new ApplicationInstanceManager(_ui, _process, wake);
            _gate.Initialize();

            if (_gate.IsFirstInstance)
                return true;

            if (wake)
                Log.Information("Second copy started: the running one was asked to come forward, this one stops here.");
            else
                Log.Information("Second hidden copy started (autostart): the running one is left alone, this one stops here.");
            return false;
        }

        private void AttachTrayIcon()
        {
            _pendingEdits = Resolve<IUnsavedSettingsService>();
            _trayIcon = Resolve<ITrayIconService>();
            _trayIcon.Initialize(BringUpMainWindow, () => _ = _ui.InvokeAfterInputAsync(QuitFromTray));
        }

        private void BringUpMainWindow() => _mainWindow?.ShowMainWindow();

        // Queued behind pending input (see AttachTrayIcon) so the menu click cannot also answer the prompt.
        // Only this route asks about unsaved edits; logoff and OnExit quit without asking.
        private void QuitFromTray()
        {
            bool mayQuit = _pendingEdits?.ConfirmExit() ?? true;
            if (mayQuit)
                ShutdownApp(QuitReason.Menu);
            else
                Log.Information("Quit from tray cancelled; there are unsaved edits.");
        }

        // The steps run on the thread pool (see QuitSequence) within one shared budget. On a session end this
        // runs inside WM_QUERYENDSESSION, so Windows waits for it; the plan keeps that wait under its ~5 s.
        // Rule 23: Oogrust is saved as off and every screen gets its normal colour back before the engine wakes
        // dimmed screens, so those wake to the normal brightness, not the Oogrust one. What does not make it in
        // time is put back on the next start (rule 25). A second copy never had any of these.
        private void BringScreensBack(QuitPlan plan)
        {
            Log.Information("Quitting; returning every screen to its normal state (budget {Budget}).", plan.Budget);

            var results = QuitSequence.Run(plan, step => step switch
            {
                QuitStep.TvBack when _tvSwitcher is { } tv => () => Task.Run(tv.BackToMonitorsIfUnconfirmed),
                QuitStep.EyeComfort when _eyeComfort is { } eyes => eyes.SwitchOffForExitAsync,
                QuitStep.Screens when _engine is { } engine => engine.StopAsync,
                _ => null,
            });

            foreach (var result in results)
            {
                if (result.Outcome is QuitOutcome.Failed)
                    Log.Error(result.Failure, "Quit step {Step} failed.", result.Step);
                else if (result.Outcome is QuitOutcome.TimedOut or QuitOutcome.Skipped)
                    Log.Warning("Quit step {Step}: {Outcome} (budget {Budget}); quitting anyway.", result.Step, result.Outcome, plan.Budget);
            }
        }

        private void ReleaseShell()
        {
            _trayIcon?.Dispose();
            _gate?.Dispose();
        }
    }
}
