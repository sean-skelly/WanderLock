using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System.IO;

namespace BLEUnlockWin;

/// <summary>
/// Static service registration for the DI container. This is the app's composition root:
/// App.xaml.cs resolves MainWindow from it and everything else is constructor-injected.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Build a service provider with all required services registered.
    /// </summary>
    /// <param name="settingsFilePath">Settings file location; defaults to <see cref="SettingsService.DefaultFilePath"/>.</param>
    /// <param name="simulateBluetooth">Use the three simulated devices instead of real Bluetooth (<c>--simulate</c>).</param>
    public static ServiceProvider ConfigureServices(string? settingsFilePath = null, bool simulateBluetooth = false)
    {
        var services = new ServiceCollection();

        // Model / services — one shared instance of each for the app's lifetime
        if (simulateBluetooth)
        {
            services.AddSingleton(_ => new BleService());
        }
        else
        {
            // Resolved on the UI thread at startup, so advertisements are posted there.
            services.AddSingleton<IAdvertisementSource>(_ => new WinRtAdvertisementSource(SynchronizationContext.Current));
            services.AddSingleton(sp => new BleService(
                TimeSpan.FromSeconds(4), sp.GetRequiredService<IAdvertisementSource>()));
        }
        services.AddSingleton<IDeviceService>(sp => sp.GetRequiredService<BleService>());

        services.AddSingleton(sp => new SettingsService(
            settingsFilePath ?? SettingsService.DefaultFilePath,
            sp.GetRequiredService<BleService>()));

        services.AddSingleton(_ => new NotificationService(
            Path.Combine(Path.GetTempPath(), "bleunlock_notifications.json")));
        services.AddSingleton<INotificationService>(sp => sp.GetRequiredService<NotificationService>());

        // Proximity automation (Phase 6)
        services.AddSingleton<IIdleTimeSource, WindowsIdleTimeSource>();
        // Resolved on the UI thread at startup, so sleep/wake events are posted there.
        services.AddSingleton<ISystemPowerEvents>(_ => new WindowsPowerEvents(SynchronizationContext.Current));
        // DRY RUN: lock actions are reported, not performed, until real readings have been checked on this PC.
        // Switch to WindowsWorkstation (never while simulating: the simulated tag is below the lock threshold).
        services.AddSingleton<IWorkstation, DryRunWorkstation>();
        services.AddSingleton(sp => new ProximityMonitor(MonotonicClock.Now, AutomationSettings(sp)));
        services.AddSingleton(sp => new ProximityAutomationEngine(
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<IIdleTimeSource>(),
            sp.GetRequiredService<IWorkstation>(),
            AutomationSettings(sp)));
        services.AddSingleton<ProximityAutomationHost>();
        // The real workstation, for the explicit Lock Screen Now command only (automation uses IWorkstation above).
        services.AddSingleton<WindowsWorkstation>();
        services.AddSingleton<ILaunchAtLogin>(_ => new RegistryLaunchAtLogin(RegistryLaunchAtLogin.CurrentExecutableCommand()));

        // What happens around a lock (Phase 9): notifications, pausing media, the user's event script.
        // Resolved on the UI thread at startup, so session events are posted there.
        services.AddSingleton<ISessionEvents>(_ => new WindowsSessionEvents(SynchronizationContext.Current));
        services.AddSingleton<IMediaSessions, SmtcMediaSessions>();
        services.AddSingleton<IProcessLauncher, ProcessLauncher>();
        services.AddSingleton(sp => new MediaPauser(
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<ISessionEvents>(),
            sp.GetRequiredService<IMediaSessions>(),
            () => sp.GetRequiredService<SettingsService>().Settings,
            IsDryRun(sp)));
        services.AddSingleton(sp => new EventScript(
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<BleService>(),
            sp.GetRequiredService<IProcessLauncher>(),
            EventScript.DefaultPath,
            IsDryRun(sp)));
        // Toasts, with the tray balloon as the fallback (the tray icon is only resolved if a toast fails).
        services.AddSingleton<IToastNotifier>(sp =>
            new WindowsToastNotifier((title, text) => sp.GetRequiredService<TrayIcon>().Notify(title, text)));
        services.AddSingleton(sp => new LockNotifier(
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<BleService>(),
            sp.GetRequiredService<IToastNotifier>(),
            () => sp.GetRequiredService<SettingsService>().Settings,
            IsDryRun(sp)));

        // View models
        services.AddSingleton<DeviceViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AutomationViewModel>();
        services.AddSingleton<ITrayHost>(sp => new AppTrayHost(sp));
        services.AddSingleton<TrayMenuViewModel>();

        // Views: the tray icon is the app's UI; MainWindow is the optional status window.
        services.AddSingleton<TrayIcon>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    /// <summary>Automatic locks are simulated: nothing real may happen around them either.</summary>
    private static bool IsDryRun(IServiceProvider sp) => sp.GetRequiredService<IWorkstation>() is DryRunWorkstation;

    /// <summary>
    /// The saved settings, reset to the defaults (keeping the monitored devices) if they are invalid,
    /// so a bad settings file can't stop the app and the tray menu edits the settings actually in use.
    /// </summary>
    private static Settings AutomationSettings(IServiceProvider sp)
    {
        var service = sp.GetRequiredService<SettingsService>();
        try
        {
            service.Settings.Validate();
        }
        catch (ArgumentOutOfRangeException)
        {
            service.UpdateSettings(new Settings());
        }
        return service.Settings;
    }
}
