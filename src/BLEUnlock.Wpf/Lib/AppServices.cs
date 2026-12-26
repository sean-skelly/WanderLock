using System.Diagnostics.CodeAnalysis;
using System.Net.Http;

namespace BLEUnlock.Wpf;

/// <summary>
/// The app's composition root: creates every service once, top to bottom in the order written here, and disposes
/// them in reverse. Each class receives what it needs through its constructor; nothing looks services up.
/// </summary>
/// <remarks>
/// Create it on the UI thread: the Windows event sources (Bluetooth, sleep and wake, session lock and unlock) capture
/// the thread's synchronization context so their callbacks arrive there. The tray icon is created separately, by
/// <see cref="CreateTrayIcon"/>, once the app is ready to show it.
/// </remarks>
public sealed class AppServices : IDisposable
{
    /// <summary>Where releases are published (PLAN §6 decision 11).</summary>
    public const string ReleasesRepository = "sean-skelly/BLEUnlockWin";

    /// <summary>
    /// Update checks are built but off while the repository is private: GitHub's unauthenticated API can't see
    /// its releases (PLAN §6 decision 11). Set to true once it is public; the Updates submenu then appears.
    /// </summary>
    public const bool UpdateChecksEnabled = false;

    private readonly List<IDisposable> _owned = [];
    private bool _disposed;

    /// <param name="settingsFilePath">Settings file location; defaults to <see cref="SettingsService.DefaultFilePath"/>.</param>
    /// <param name="simulateBluetooth">Use the three simulated devices instead of real Bluetooth (<c>--simulate</c>).</param>
    /// <param name="liveLocking">Lock and unlock for real instead of the dry run (<c>--live</c>, for a test machine).</param>
    public AppServices(string? settingsFilePath = null, bool simulateBluetooth = false, bool liveLocking = false)
    {
        try
        {
            // UI text in the Windows display language (falls back to English)
            Strings = new ResourceStrings();

            // Settings and secrets (paired-device keys, the unlock password), encrypted for the user's account
            var protector = new DpapiSecretProtector();
            Settings = new SettingsService(settingsFilePath ?? SettingsService.DefaultFilePath, protector);
            Passwords = new PasswordStore(PasswordStore.DefaultPath, protector);
            Settings settings() => Settings.Settings; // the current settings, read when needed

            // Bluetooth. Real advertisements are posted to this thread; names are read over brief LE connections to
            // follow phones whose address rotates (PLAN §4 Risk 4 step 4).
            Ble = simulateBluetooth
                ? Own(new BleService(new SimulatedAdvertisementSource()))
                : Own(new BleService(Own(new WinRtAdvertisementSource(SynchronizationContext.Current)),
                    nameReader: new WinRtDeviceNameReader()));

            // Windows. DRY RUN by default: lock actions are reported, not performed, until real readings have been
            // checked on this PC. --live uses the real workstation (the one Lock Screen Now uses) for a test machine.
            var realWorkstation = Own(new WindowsWorkstation());
            Workstation = liveLocking ? realWorkstation : new DryRunWorkstation(WindowsWorkstation.IsScreensaverSet);
            var power = Own(new WindowsPowerEvents(SynchronizationContext.Current));
            var session = Own(new WindowsSessionEvents(SynchronizationContext.Current));
            var display = Own(new WindowsDisplayEvents());
            var urls = new ShellUrlOpener();

            // The sign-in plug-in (Phase 11), once Install Unlock Support… has put it in place; the menu offers to
            // update it when it isn't the one this copy of the app carries
            var installer = UnlockSupportInstaller.ForThisComputer(untilRestart: BuildInfo.IsDevelopmentBuild);
            var developmentSource = BuildInfo.IsDevelopmentBuild ? UnlockSupportInstaller.DefaultSource : null;
            UnlockSupport = new UnlockSupport(installer, () => BundledUnlockSupport.OpenCarried(developmentSource));

            // Toasts, with the tray balloon as the fallback once the tray icon exists
            var toasts = new WindowsToastNotifier(
                (title, text) => Tray?.Notify(title, text),
                iconPath: () =>
                {
                    AppIcons.SavePng(WindowsToastNotifier.DefaultIconPath, 256);
                    return WindowsToastNotifier.DefaultIconPath;
                });

            // Updates (Phase 12, macOS checkUpdate.swift)
            var updates = new UpdateChecker(
                new GitHubReleaseSource(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, ReleasesRepository),
                Settings, BuildInfo.Version, () => DateTimeOffset.Now, toasts, Strings, UpdateChecksEnabled);

            // Presence from the monitored devices' signal (Phase 6); the event script reports its strongest reading.
            Monitor = new ProximityMonitor(MonotonicClock.Now, Settings.Settings);

            // The parts that react to automation and unlocking (Phase 9), told in this order once the engine and the
            // unlocker have acted. The notifier watches Bluetooth from here on, so a problem at startup is reported.
            Devices = new DeviceViewModel(Ble, Strings, Settings, toasts);
            Automation = new AutomationViewModel(Workstation, Ble, Strings);
            UpdateChecks = Own(new AutomaticUpdateChecks(updates));
            Reactions = new AutomationReactions([
                Automation,
                Own(new LockNotifier(Ble, toasts, settings, Strings)),
                new MediaPauser(new SmtcMediaSessions(), settings),
                new EventScript(Monitor, Ble, new ProcessLauncher(), EventScript.DefaultPath),
                UpdateChecks,
            ]);

            // The rest of the decision path (Phase 6 and 11): the engine and the unlocker
            Engine = Own(new ProximityAutomationEngine(Monitor, new WindowsIdleTimeSource(), Workstation, Settings.Settings,
                Reactions));
            var manualLock = new ManualLock(realWorkstation, settings);
            Unlocker = Own(new ProximityUnlocker(Monitor, Engine, manualLock, Workstation, session, display,
                new PipeUnlockRequester(), UnlockSupport, Passwords, MonotonicClock.Now, settings, Reactions));

            // The saved monitored and paired devices go to Bluetooth, and the settings to the engine, now and after
            // each change; then the host connects Bluetooth and sleep and wake to the decision path.
            Own(new SettingsBinding(Settings, Ble, Engine));
            Host = Own(new ProximityAutomationHost(Ble, Monitor, Engine, power));

            // The tray menu
            TrayHost = new AppTrayHost(manualLock, Passwords, Strings, urls);
            TrayMenu = new TrayMenuViewModel(Ble, Devices, Settings, Monitor, Automation,
                new RegistryLaunchAtLogin(RegistryLaunchAtLogin.CurrentExecutableCommand()), TrayHost, Strings, updates,
                UnlockSupport);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public IStrings Strings { get; }

    public SettingsService Settings { get; }

    public IPasswordStore Passwords { get; }

    public BleService Ble { get; }

    /// <summary>What automation locks: the dry run unless <c>--live</c>.</summary>
    public IWorkstation Workstation { get; }

    public IUnlockSupport UnlockSupport { get; }

    public DeviceViewModel Devices { get; }

    public AutomationViewModel Automation { get; }

    public AutomaticUpdateChecks UpdateChecks { get; }

    /// <summary>The parts that react to automation and unlocking, in the order they hear the news.</summary>
    public AutomationReactions Reactions { get; }

    public ProximityMonitor Monitor { get; }

    public ProximityAutomationEngine Engine { get; }

    public ProximityUnlocker Unlocker { get; }

    public ProximityAutomationHost Host { get; }

    public ITrayHost TrayHost { get; }

    public TrayMenuViewModel TrayMenu { get; }

    /// <summary>The tray icon, once <see cref="CreateTrayIcon"/> has shown it.</summary>
    public TrayIcon? Tray { get; private set; }

    /// <summary>Show the tray icon, the app's UI (once; later calls return the same icon).</summary>
    [ExcludeFromCodeCoverage(Justification = "Shows the real notification-area icon")]
    public TrayIcon CreateTrayIcon()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Tray ??= Own(new TrayIcon(TrayMenu));
    }

    /// <summary>Dispose every service this created, the most recent first (the tray icon goes first).</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        for (var i = _owned.Count - 1; i >= 0; i--)
            _owned[i].Dispose();
        _owned.Clear();
    }

    private T Own<T>(T service) where T : IDisposable
    {
        _owned.Add(service);
        return service;
    }
}
