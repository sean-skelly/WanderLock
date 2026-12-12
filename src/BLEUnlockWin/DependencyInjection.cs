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
    public static ServiceProvider ConfigureServices(string? settingsFilePath = null)
    {
        var services = new ServiceCollection();

        // Model / services — one shared instance of each for the app's lifetime
        services.AddSingleton<BleService>();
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
        // SIMULATION MODE: simulated RSSI must never lock the real PC. Switch to WindowsWorkstation
        // together with real Bluetooth in Phase 5.
        services.AddSingleton<IWorkstation, DryRunWorkstation>();
        services.AddSingleton(sp => new ProximityMonitor(MonotonicClock.Now, AutomationSettings(sp)));
        services.AddSingleton(sp => new ProximityAutomationEngine(
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<IIdleTimeSource>(),
            sp.GetRequiredService<IWorkstation>(),
            AutomationSettings(sp)));
        services.AddSingleton<ProximityAutomationHost>();

        // View models
        services.AddSingleton<DeviceViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AutomationViewModel>();

        // Views
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// The saved settings if they are valid, otherwise the defaults, so a bad settings file can't stop the app.
    /// </summary>
    private static Settings AutomationSettings(IServiceProvider sp)
    {
        var settings = sp.GetRequiredService<SettingsService>().Settings;
        try
        {
            settings.Validate();
            return settings;
        }
        catch (ArgumentOutOfRangeException)
        {
            return new Settings();
        }
    }
}
