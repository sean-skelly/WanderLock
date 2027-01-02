using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WanderLock.Wpf;

/// <summary>
/// Interaction logic for App.xaml. A tray app: there is no StartupUri and no window at startup. The tray icon
/// is the UI. Only Quit ends the app.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Starts the WPF app; AppServices, which it builds, is tested")]
public partial class App : Application
{
    private const string SingleInstanceName = @"Local\WanderLock.SingleInstance";

    private Mutex? _singleInstance;
    private AppServices? _services;
    private DispatcherTimer? _automationTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // The few small windows don't need the graphics card. With it, the first one costs about 40 MB more, until the app quits.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        // Themed WinForms controls for the tray menu, and the task dialog used by Check for Updates…, in Windows'
        // light or dark app mode (set before any WinForms control is made).
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetColorMode(System.Windows.Forms.SystemColorMode.System);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // The elevated copy started by Install / Remove Unlock Support and Set / Remove Password: do that, report it, and exit.
        var strings = new ResourceStrings();
        var exitCode = UnlockSupportCommand.Run(e.Args, UnlockSupportInstaller.ForThisComputer(untilRestart: BuildInfo.IsDevelopmentBuild),
            WindowsPasswordStore.ForSignedInUser, strings,
            (text, isError) => MessageBox.Show(text, AppInfo.Name, MessageBoxButton.OK,
                isError ? MessageBoxImage.Error : MessageBoxImage.Information),
            passwords =>
            {
                var dialog = new SetPasswordViewModel(passwords, strings);
                return new PasswordAnswer(new SetPasswordWindow(dialog).ShowDialog() == true, dialog.Failure);
            },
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
            MessageBox.Show(strings[Text.AlreadyRunning],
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

        if (StartHint.For(_services.Ble, _services.Settings.Settings, _services.Strings) is { } hint)
            tray.ShowHint(hint.Title, hint.Message);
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
        services.Host.Start();
        services.UnlockSupportUpdate.Start();
        // Startup check now, then two seconds after each unlock (does nothing unless the user turned automatic checks on).
        _ = services.UpdateChecks.StartAsync();

        _automationTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        var tick = new AutomationTick(services.Host, services.IdentifyLog, services.Unlocker, services.Automation.Refresh, tray.Refresh, services.Log);
        _automationTimer.Tick += (_, _) => tick.Tick();
        _automationTimer.Start();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _services?.Run.SessionEnds(shuttingDown: e.ReasonSessionEnding == ReasonSessionEnding.Shutdown);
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
