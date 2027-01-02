using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;

namespace WanderLock.Wpf;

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
    /// <summary>Where releases are published (DECISIONS.md 11).</summary>
    public const string ReleasesRepository = "sean-skelly/WanderLock";

    /// <summary>
    /// Whether the menu has the Updates submenu. The automatic checks in it are a setting, off until the user turns them on.
    /// </summary>
    public const bool UpdateChecksEnabled = true;

    /// <summary>What an update can be downloaded as, the best first: the single exe (DECISIONS.md 13).</summary>
    private static readonly string[] DownloadTypes = [".exe", ".msi", ".zip"];

    private readonly List<IDisposable> _owned = [];
    private bool _disposed;

    /// <param name="settingsFilePath">Settings file location; defaults to <see cref="WindowsAppFiles.Default"/>. With
    /// another one, the passwords, the event script and the logs are looked for beside it.</param>
    /// <param name="simulateBluetooth">Use the three simulated devices instead of real Bluetooth (<c>--simulate</c>), and log
    /// nothing: what they do would only confuse.</param>
    /// <param name="dryRun">Report automatic locks and unlocks instead of making them (<c>--dry-run</c>, <c>--simulate</c>).</param>
    /// <param name="created">Called once every service exists, as the last step of starting; for tests of a failing start.</param>
    public AppServices(string? settingsFilePath = null, bool simulateBluetooth = false, bool dryRun = false, Action? created = null)
    {
        try
        {
            // UI text in the Windows display language (falls back to English)
            Strings = new ResourceStrings();

            // The log, as detailed as the settings say; Normal until they are loaded. A new day's file starts with what
            // the app is and how it is set up.
            string version() => $"{AppInfo.Name} {BuildInfo.Version}{(BuildInfo.IsDevelopmentBuild ? " (development build)" : "")}{(dryRun ? ", dry run" : "")}, Windows {Environment.OSVersion.Version}";
            string settingsLine() => $"Settings: {SettingsText.All(Settings!.Settings)}";
            var files = settingsFilePath is null ? WindowsAppFiles.Default : WindowsAppFiles.Beside(settingsFilePath);
            Func<IReadOnlyList<string>> introduction = () => []; // the first file gets these lines below, as they are known
            var logFile = new FileLog(files.Logs, () => DateTime.Now, () => Settings?.Settings.LogDetail ?? LogDetail.Normal,
                () => introduction());
            Log = simulateBluetooth ? NoLog.Instance
                : new RedactingLog(logFile, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.UserName, Environment.MachineName);
            Run = new RunLog(Log, simulateBluetooth ? [] : logFile.NewestMessages()); // read before anything is written

            // Settings, and whether an unlock password is stored: only the sign-in plug-in can read it
            Settings = new SettingsService(new SettingsFile(files.Settings), Log, BuildInfo.Version);
            // Only now: they say whether anything is to be logged.
            Run.Started(version());
            Log.Info($"{settingsLine()}");
            Passwords = WindowsPasswordStore.ForThisUser(files.Passwords);
            Settings settings() => Settings.Settings; // the current settings, read when needed

            // Bluetooth. Real advertisements are posted to this thread; names are read over brief LE connections to
            // follow phones whose address rotates (DECISIONS.md 20), and a paired device has the name Windows keeps.
            Ble = simulateBluetooth
                ? Own(new BleService(new SimulatedAdvertisementSource(), Log))
                : Own(new BleService(Own(new WinRtAdvertisementSource(SynchronizationContext.Current)), Log,
                    nameReader: new WinRtDeviceNameReader(Log), pairedNames: Own(new WindowsPairedDeviceNames())));

            // Windows. Automation locks for real; a dry run reports what it would do instead.
            Workstation = dryRun ? new DryRunWorkstation() : Own(new WindowsWorkstation(Log));
            var power = Own(new WindowsPowerEvents(SynchronizationContext.Current));
            var session = Own(new WindowsSessionEvents(SynchronizationContext.Current, Log));
            var display = Own(new WindowsDisplayEvents(Log));
            var urls = new ShellUrlOpener();
            var processes = new ProcessLauncher();

            // The sign-in plug-in, once Install Unlock Support… has put it in place; the menu offers to
            // update it when this copy of the app carries a newer one
            var installer = UnlockSupportInstaller.ForThisComputer(untilRestart: BuildInfo.IsDevelopmentBuild);
            var developmentSource = BuildInfo.IsDevelopmentBuild ? UnlockSupportInstaller.DefaultSource : null;
            var unlockSupport = new UnlockSupport(installer, () => BundledUnlockSupport.OpenCarried(developmentSource),
                PlugInVersion.Carried, PlugInVersion.Required, BuildInfo.IsDevelopmentBuild);
            UnlockSupport = unlockSupport;

            // Toasts, with the tray balloon as the fallback once the tray icon exists
            var toasts = new WindowsToastNotifier(
                Log,
                SynchronizationContext.Current,
                (title, text, clicked) => Tray?.Notify(title, text, clicked),
                iconPath: () =>
                {
                    var path = WindowsToastNotifier.DefaultIconPath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var file = File.Create(path);
                    AppIcons.WritePng(file, 256);
                    return path;
                });

            // Updates (macOS checkUpdate.swift)
            var updates = new UpdateChecker(
                new GitHubReleaseSource(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, ReleasesRepository),
                Settings, BuildInfo.Version, DownloadTypes, () => DateTimeOffset.Now, toasts, Strings, Log, UpdateChecksEnabled,
                notificationClicked: () => _ = RequestedUpdateCheck?.RunAsync());

            // Presence from the monitored devices' signal; the event script reports its strongest reading.
            Monitor = new ProximityMonitor(MonotonicClock.Now, Settings.Settings);

            // The parts that react to automation and unlocking, told in this order once the engine and the
            // unlocker have acted. The notifier watches Bluetooth from here on, so a problem at startup is reported.
            Devices = new DeviceViewModel(Ble, Strings, Settings, toasts, Log);
            Automation = new AutomationViewModel(Workstation, Ble, Strings);
            UpdateChecks = Own(new AutomaticUpdateChecks(updates));
            var idle = new WindowsIdleTimeSource();
            var numbers = new DeviceNumbers();
            var signalLog = new SignalLog(Log, Monitor, numbers, () => Ble.GetNearbyDevices().Count(d => !d.IsMonitored));
            Reactions = new AutomationReactions([
                new AutomationLog(Log, idle, Monitor, settings, numbers),
                signalLog,
                Automation,
                Own(new LockNotifier(Ble, toasts, settings, Strings)),
                new MediaPauser(new SmtcMediaSessions(Log), settings, Log),
                new EventScript(Monitor, Ble, processes, WindowsEventScript.CommandFor(files.EventScript), Log),
                UpdateChecks,
            ], failed: ex => Log.UnexpectedError("A reaction to a lock or unlock failed", ex));

            // The rest of the decision path: the engine and the unlocker
            Engine = Own(new ProximityAutomationEngine(Monitor, idle, Workstation, Settings.Settings,
                Reactions));
            Unlocker = Own(new ProximityUnlocker(Monitor, Engine, Workstation, session, display, idle,
                new PipeUnlockRequester(), UnlockSupport, Passwords, MonotonicClock.Now, settings, Reactions));

            // The saved monitored and followed devices go to Bluetooth, and the settings to the engine, now and after
            // each change; then the host connects Bluetooth and sleep and wake to the decision path.
            Own(new SettingsBinding(Settings, Ble, Engine));
            Host = Own(new ProximityAutomationHost(Ble, Monitor, Engine, signalLog, power, Log));

            // The tray menu, and what the log says about its Identify Nearby Devices
            var identifier = new NearbyIdentifier(Ble);
            IdentifyLog = new IdentifyLog(Log, identifier, settings, MonotonicClock.Now);
            TrayHost = new AppTrayHost(Passwords, Strings, urls, new LogFolder(files.Logs, urls), UnlockSupport,
                new EventScriptEditor(files.EventScript, processes, Log), Log);
            RequestedUpdateCheck = new RequestedUpdateCheck(updates, TrayHost);
            UnlockSupportUpdate = Own(new UnlockSupportUpdate(UnlockSupport, Settings, TrayHost, toasts, Strings));
            var launchAtLogin = new RegistryLaunchAtLogin(RegistryLaunchAtLogin.CurrentExecutableCommand(), Log);
            TrayMenu = new TrayMenuViewModel(Ble, Devices, identifier, Settings, Monitor, Automation,
                launchAtLogin, TrayHost, Strings, updates, RequestedUpdateCheck, UnlockSupportUpdate,
                UnlockSupport, Passwords);

            string state() => $"State: unlock support {unlockSupport.Description}, password {(Passwords.HasPassword ? "stored" : "not stored")}, starts with Windows: {(launchAtLogin.IsEnabled ? "yes" : "no")}";
            Log.Info($"{state()}");
            Run.Computer(TimeSpan.FromMilliseconds(Environment.TickCount64), dryRun ? null : Workstation.IsLocked);
            introduction = () => [RunLog.StillRunning(version()), settingsLine(), state()];
            created?.Invoke();
        }
        catch (Exception ex)
        {
            Log?.UnexpectedError("Starting failed", ex); // null if creating the log is what failed
            Dispose();
            throw;
        }
    }

    public IStrings Strings { get; }

    /// <summary>The log files; nothing with the simulated devices.</summary>
    public ILog Log { get; }

    /// <summary>Logs the run's start and end, and whether the last one had no end.</summary>
    public RunLog Run { get; }

    /// <summary>Logs whether nearby devices can be identified; tick it once a second.</summary>
    public IdentifyLog IdentifyLog { get; }

    public SettingsService Settings { get; }

    public IPasswordStore Passwords { get; }

    public BleService Ble { get; }

    /// <summary>What automation locks: this PC, or nothing in a dry run.</summary>
    public IWorkstation Workstation { get; }

    public IUnlockSupport UnlockSupport { get; }

    public DeviceViewModel Devices { get; }

    public AutomationViewModel Automation { get; }

    public AutomaticUpdateChecks UpdateChecks { get; }

    /// <summary>Check for Updates…, and the same by clicking the notification about a new version.</summary>
    public RequestedUpdateCheck RequestedUpdateCheck { get; }

    /// <summary>Update Unlock Support…, and the notification about it.</summary>
    public UnlockSupportUpdate UnlockSupportUpdate { get; }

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
        return Tray ??= Own(new TrayIcon(TrayMenu, new TrayToolTip(TrayMenu.Status, Workstation), Log));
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
        Run?.Stopped(); // null if creating the log failed
    }

    private T Own<T>(T service) where T : IDisposable
    {
        _owned.Add(service);
        return service;
    }
}
