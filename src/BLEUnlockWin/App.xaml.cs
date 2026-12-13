using BLEUnlockWin.Model.Services;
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

        _services = DependencyInjection.ConfigureServices(simulateBluetooth: e.Args.Contains("--simulate"));
        var strings = _services.GetRequiredService<IStrings>();
        TExtension.Strings = strings; // for the Status Window XAML
        // First: registers the saved monitored and paired devices with Bluetooth.
        _services.GetRequiredService<SettingsBinding>();

        var tray = _services.GetRequiredService<TrayIcon>();
        StartAutomation(_services, tray);

        if (_services.GetRequiredService<BleService>().GetMonitoredUuids().Count == 0)
            tray.ShowHint(strings.T("running_hint_title"), strings.T("running_hint_text"));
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
        host.Start();
        // Startup check now, then two seconds after each unlock (does nothing while update checks are off).
        _ = services.GetRequiredService<AutomaticUpdateChecks>().StartAsync();

        _automationTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _automationTimer.Tick += (_, _) =>
        {
            host.Tick();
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
