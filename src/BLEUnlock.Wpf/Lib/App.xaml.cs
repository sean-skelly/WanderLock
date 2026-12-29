using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Threading;

namespace BLEUnlock.Wpf;

/// <summary>
/// Interaction logic for App.xaml. A tray app: there is no StartupUri and no window at startup. The tray icon
/// is the UI. Only Quit ends the app.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Starts the WPF app; AppServices, which it builds, is tested")]
public partial class App : Application
{
    private const string SingleInstanceName = @"Local\BLEUnlockWin.SingleInstance";

    private Mutex? _singleInstance;
    private AppServices? _services;
    private DispatcherTimer? _automationTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Themed WinForms controls for the tray menu, and the task dialog used by Check for Updates…, in Windows'
        // light or dark app mode (set before any WinForms control is made).
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetColorMode(System.Windows.Forms.SystemColorMode.System);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // The elevated copy started by Install / Remove Unlock Support: do that, report it, and exit.
        var exitCode = UnlockSupportCommand.Run(e.Args, UnlockSupportInstaller.ForThisComputer(untilRestart: BuildInfo.IsDevelopmentBuild), new ResourceStrings(),
            (text, isError) => MessageBox.Show(text, AppInfo.Name, MessageBoxButton.OK,
                isError ? MessageBoxImage.Error : MessageBoxImage.Information),
            BundledUnlockSupport.Open, BuildInfo.IsDevelopmentBuild ? UnlockSupportInstaller.DefaultSource : null);
        if (exitCode is { } code)
        {
            Shutdown(code);
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            _singleInstance.Dispose();
            _singleInstance = null;
            MessageBox.Show(new ResourceStrings()[Text.AlreadyRunning],
                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var options = StartupOptions.Parse(e.Args);
        // Every service, created here on the UI thread; the saved devices are registered with Bluetooth.
        _services = new AppServices(simulateBluetooth: options.SimulateBluetooth, dryRun: options.DryRun);

        LogUnexpectedErrors(_services.Log);

        var tray = _services.CreateTrayIcon();
        StartAutomation(_services, tray);

        if (_services.Ble.GetMonitoredUuids().Count == 0)
            tray.ShowHint(_services.Strings[Text.RunningHintTitle], _services.Strings[Text.RunningHintText]);

        // macOS: ask for the password at launch when unlocking would need it and none is stored.
        if (SetPasswordViewModel.ShouldAskAtLaunch(_services.Settings.Settings, _services.Passwords, _services.UnlockSupport.IsInstalled))
            _services.TrayHost.ShowSetPassword();
    }

    /// <summary>Log what ends the app, or would go unseen in a background task, with where it happened.</summary>
    private static void LogUnexpectedErrors(ILog log)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                log.UnexpectedError("The app stops after an unexpected error", error);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => log.UnexpectedError("A background task failed", e.Exception);
    }

    /// <summary>
    /// End the app: the only way out, from the tray menu's Quit.
    /// </summary>
    public void Quit()
    {
        _services?.Log.Info($"Quit from the menu");
        Shutdown();
    }

    /// <summary>
    /// Start the proximity automation and its 1 Hz tick on the UI thread, which keeps the
    /// monitor, engine and view models single-threaded.
    /// </summary>
    private void StartAutomation(AppServices services, TrayIcon tray)
    {
        var host = services.Host;
        var unlocker = services.Unlocker;
        var status = services.Automation;
        var identifyLog = services.IdentifyLog;
        host.Start();
        // Startup check now, then two seconds after each unlock (does nothing while update checks are off).
        _ = services.UpdateChecks.StartAsync();

        _automationTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _automationTimer.Tick += (_, _) =>
        {
            host.Tick();
            identifyLog.Tick();
            unlocker.Tick();
            status.Refresh();
            tray.Refresh();
        };
        _automationTimer.Start();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _services?.Log.Info($"Windows ends the session: {(e.ReasonSessionEnding == ReasonSessionEnding.Shutdown ? "shutting down or restarting" : "signing out")}");
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _automationTimer?.Stop();
        _services?.Dispose(); // the tray icon first, then the rest in reverse order of creation
        if (_singleInstance is not null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
