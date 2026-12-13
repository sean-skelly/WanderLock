using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Threading;

using BLEUnlockWin.Localization;

namespace BLEUnlockWin;

/// <summary>
/// Interaction logic for App.xaml. A tray app: there is no StartupUri and no window at startup. The tray icon
/// is the UI; MainWindow is an optional status window opened from the tray menu. Only Quit ends the app.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceName = @"Local\BLEUnlockWin.SingleInstance";

    private Mutex? _singleInstance;
    private ServiceProvider? _services;
    private DispatcherTimer? _automationTimer;

    /// <summary>Set by <see cref="Quit"/>, so closing the status window hides it except when quitting.</summary>
    public static bool IsQuitting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Themed WinForms controls for the tray menu, and the task dialog used by Check for Updates….
        System.Windows.Forms.Application.EnableVisualStyles();
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // The elevated copy started by Install / Remove Unlock Support: do that, report it, and exit.
        var exitCode = UnlockSupportCommand.Run(e.Args, UnlockSupportInstaller.ForThisComputer(), new ResourceStrings(),
            (text, isError) => MessageBox.Show(text, "BLE Unlock Win", MessageBoxButton.OK,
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
            MessageBox.Show(new ResourceStrings().T("already_running"),
                "BLE Unlock Win", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var options = StartupOptions.Parse(e.Args);
        _services = DependencyInjection.ConfigureServices(simulateBluetooth: options.SimulateBluetooth,
            liveLocking: options.LiveLocking);
        var strings = _services.GetRequiredService<IStrings>();
        TExtension.Strings = strings; // for the Status Window XAML
        // First: registers the saved monitored and paired devices with Bluetooth.
        _services.GetRequiredService<SettingsBinding>();

        var tray = _services.GetRequiredService<TrayIcon>();
        StartAutomation(_services, tray);

        if (_services.GetRequiredService<BleService>().GetMonitoredUuids().Count == 0)
            tray.ShowHint(strings.T("running_hint_title"), strings.T("running_hint_text"));

        // macOS: ask for the password at launch when unlocking would need it and none is stored.
        if (SetPasswordViewModel.ShouldAskAtLaunch(_services.GetRequiredService<SettingsService>().Settings,
                _services.GetRequiredService<IPasswordStore>(), _services.GetRequiredService<IUnlockRequester>().IsAvailable))
            _services.GetRequiredService<ITrayHost>().ShowSetPassword();
    }

    /// <summary>
    /// End the app: the only way out, from the tray menu's Quit.
    /// </summary>
    public void Quit()
    {
        IsQuitting = true;
        Shutdown();
    }

    /// <summary>
    /// Start the proximity automation and its 1 Hz tick on the UI thread, which keeps the
    /// monitor, engine and view models single-threaded.
    /// </summary>
    private void StartAutomation(IServiceProvider services, TrayIcon tray)
    {
        var host = services.GetRequiredService<ProximityAutomationHost>();
        var status = services.GetRequiredService<AutomationViewModel>();
        // Created before scanning starts, so a Bluetooth problem at startup is reported.
        services.GetRequiredService<LockNotifier>();
        services.GetRequiredService<MediaPauser>();
        services.GetRequiredService<EventScript>();
        var unlocker = services.GetRequiredService<ProximityUnlocker>();
        host.Start();
        // Startup check now, then two seconds after each unlock (does nothing while update checks are off).
        _ = services.GetRequiredService<AutomaticUpdateChecks>().StartAsync();

        _automationTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _automationTimer.Tick += (_, _) =>
        {
            host.Tick();
            unlocker.Tick();
            status.Refresh();
            tray.Refresh();
        };
        _automationTimer.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsQuitting = true;
        _automationTimer?.Stop();
        _services?.Dispose(); // also removes the tray icon
        if (_singleInstance != null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
