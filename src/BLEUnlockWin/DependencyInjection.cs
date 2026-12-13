using BLEUnlockWin.Icons;
using BLEUnlockWin.Localization;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Net.Http;

namespace BLEUnlockWin;

/// <summary>
/// Static service registration for the DI container. This is the app's composition root:
/// App.xaml.cs resolves MainWindow from it and everything else is constructor-injected.
/// </summary>
public static class DependencyInjection
{
    /// <summary>Where releases are published (PLAN §6 decision 11).</summary>
    public const string ReleasesRepository = "sean-skelly/BLEUnlockWin";

    /// <summary>
    /// Update checks are built but off while the repository is private: GitHub's unauthenticated API can't see
    /// its releases (PLAN §6 decision 11). Set to true once it is public; the Updates submenu then appears.
    /// </summary>
    public const bool UpdateChecksEnabled = false;

    /// <summary>
    /// Build a service provider with all required services registered.
    /// </summary>
    /// <param name="settingsFilePath">Settings file location; defaults to <see cref="SettingsService.DefaultFilePath"/>.</param>
    /// <param name="simulateBluetooth">Use the three simulated devices instead of real Bluetooth (<c>--simulate</c>).</param>
    /// <param name="liveLocking">Lock and unlock for real instead of the dry run (<c>--live</c>, for a test machine).</param>
    public static ServiceProvider ConfigureServices(string? settingsFilePath = null, bool simulateBluetooth = false,
        bool liveLocking = false)
    {
        var services = new ServiceCollection();

        // UI text in the Windows display language (falls back to English)
        services.AddSingleton<IStrings>(_ => new ResourceStrings());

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

        // Secrets (paired-device keys, the unlock password) are encrypted for the user's account.
        services.AddSingleton<ISecretProtector, DpapiSecretProtector>();
        services.AddSingleton(sp => new SettingsService(
            settingsFilePath ?? SettingsService.DefaultFilePath, sp.GetRequiredService<ISecretProtector>()));
        services.AddSingleton<IPasswordStore>(sp => new PasswordStore(
            PasswordStore.DefaultPath, sp.GetRequiredService<ISecretProtector>()));
        services.AddSingleton<ISettingsService>(sp => sp.GetRequiredService<SettingsService>());
        services.AddSingleton<IBleService>(sp => sp.GetRequiredService<BleService>());

        // Proximity automation (Phase 6)
        services.AddSingleton<IIdleTimeSource, WindowsIdleTimeSource>();
        // Resolved on the UI thread at startup, so sleep/wake events are posted there.
        services.AddSingleton<ISystemPowerEvents>(_ => new WindowsPowerEvents(SynchronizationContext.Current));
        // DRY RUN by default: lock actions are reported, not performed, until real readings have been checked on
        // this PC. --live uses the real workstation (the same instance as Lock Screen Now) for a test machine.
        if (liveLocking)
            services.AddSingleton<IWorkstation>(sp => sp.GetRequiredService<WindowsWorkstation>());
        else
            services.AddSingleton<IWorkstation, DryRunWorkstation>();
        services.AddSingleton(sp => new ProximityMonitor(MonotonicClock.Now, sp.GetRequiredService<SettingsService>().Settings));
        services.AddSingleton(sp => new ProximityAutomationEngine(
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<IIdleTimeSource>(),
            sp.GetRequiredService<IWorkstation>(),
            sp.GetRequiredService<SettingsService>().Settings));
        services.AddSingleton<ProximityAutomationHost>();
        services.AddSingleton(sp => new SettingsBinding(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<BleService>(),
            sp.GetRequiredService<ProximityAutomationEngine>()));
        // The real workstation, for the explicit Lock Screen Now command only (automation uses IWorkstation above).
        services.AddSingleton<WindowsWorkstation>();
        services.AddSingleton(sp => new ManualLock(
            sp.GetRequiredService<WindowsWorkstation>(), () => sp.GetRequiredService<SettingsService>().Settings));
        services.AddSingleton<ILaunchAtLogin>(_ => new RegistryLaunchAtLogin(RegistryLaunchAtLogin.CurrentExecutableCommand()));

        // Unlocking (Phase 11): through the sign-in plug-in once it is installed (Install Unlock Support…).
        // In the dry run the workstation never reports a lock, so nothing is asked; it reports "Would unlock" instead.
        services.AddSingleton<IDisplayEvents>(_ => new WindowsDisplayEvents());
        services.AddSingleton(_ => UnlockSupportInstaller.ForThisComputer());
        services.AddSingleton<IUnlockRequester>(sp =>
        {
            var installer = sp.GetRequiredService<UnlockSupportInstaller>();
            return new PipeUnlockRequester(() => installer.IsInstalled);
        });
        services.AddSingleton(sp => new ProximityUnlocker(
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<ManualLock>(),
            sp.GetRequiredService<IWorkstation>(),
            sp.GetRequiredService<ISessionEvents>(),
            sp.GetRequiredService<IDisplayEvents>(),
            sp.GetRequiredService<IUnlockRequester>(),
            sp.GetRequiredService<IPasswordStore>(),
            MonotonicClock.Now,
            () => sp.GetRequiredService<SettingsService>().Settings));
        services.AddSingleton<IUnlockEvents>(sp => sp.GetRequiredService<ProximityUnlocker>());

        // What happens around a lock (Phase 9): notifications, pausing media, the user's event script.
        // Resolved on the UI thread at startup, so session events are posted there.
        services.AddSingleton<ISessionEvents>(_ => new WindowsSessionEvents(SynchronizationContext.Current));
        services.AddSingleton<IMediaSessions, SmtcMediaSessions>();
        services.AddSingleton<IProcessLauncher, ProcessLauncher>();
        services.AddSingleton(sp => new MediaPauser(
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<ManualLock>(),
            sp.GetRequiredService<ISessionEvents>(),
            sp.GetRequiredService<IMediaSessions>(),
            () => sp.GetRequiredService<SettingsService>().Settings));
        services.AddSingleton(sp => new EventScript(
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<BleService>(),
            sp.GetRequiredService<IProcessLauncher>(),
            EventScript.DefaultPath,
            sp.GetRequiredService<IUnlockEvents>()));
        // Toasts, with the tray balloon as the fallback (the tray icon is only resolved if a toast fails).
        services.AddSingleton<IToastNotifier>(sp =>
            new WindowsToastNotifier(
                (title, text) => sp.GetRequiredService<TrayIcon>().Notify(title, text),
                iconPath: () =>
                {
                    AppIcons.SavePng(WindowsToastNotifier.DefaultIconPath, 256);
                    return WindowsToastNotifier.DefaultIconPath;
                }));
        services.AddSingleton<IUrlOpener, ShellUrlOpener>();
        services.AddSingleton(sp => new LockNotifier(
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<BleService>(),
            sp.GetRequiredService<IToastNotifier>(),
            () => sp.GetRequiredService<SettingsService>().Settings,
            sp.GetRequiredService<IStrings>(),
            sp.GetRequiredService<IUnlockEvents>()));

        // Updates (Phase 12, macOS checkUpdate.swift)
        services.AddSingleton<IReleaseSource>(_ => new GitHubReleaseSource(
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, ReleasesRepository));
        services.AddSingleton(sp => new UpdateChecker(
            sp.GetRequiredService<IReleaseSource>(),
            sp.GetRequiredService<SettingsService>(),
            AppInfo.Version,
            () => DateTimeOffset.Now,
            sp.GetRequiredService<IToastNotifier>(),
            sp.GetRequiredService<IStrings>(),
            UpdateChecksEnabled));
        services.AddSingleton(sp => new AutomaticUpdateChecks(
            sp.GetRequiredService<UpdateChecker>(), sp.GetRequiredService<ISessionEvents>()));

        // View models
        services.AddSingleton<DeviceViewModel>();
        services.AddSingleton(sp => new AutomationViewModel(
            sp.GetRequiredService<ProximityMonitor>(),
            sp.GetRequiredService<ProximityAutomationEngine>(),
            sp.GetRequiredService<IWorkstation>(),
            sp.GetRequiredService<DeviceViewModel>(),
            sp.GetRequiredService<IStrings>(),
            unlock: sp.GetRequiredService<IUnlockEvents>()));
        services.AddSingleton<ITrayHost>(sp => new AppTrayHost(sp, sp.GetRequiredService<IStrings>(), sp.GetRequiredService<IUrlOpener>()));
        services.AddSingleton<TrayMenuViewModel>();

        // Views: the tray icon is the app's UI; MainWindow is the optional status window.
        services.AddSingleton<TrayIcon>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }
}
