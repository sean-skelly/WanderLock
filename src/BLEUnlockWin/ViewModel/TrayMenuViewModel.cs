using System.IO;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;

namespace BLEUnlockWin.ViewModel;

/// <summary>
/// What the tray icon shows.
/// </summary>
public enum TrayIconState
{
    /// <summary>No device monitored.</summary>
    Idle,
    /// <summary>Monitoring, and the user counts as present.</summary>
    Present,
    /// <summary>Monitoring, and the user counts as away (locked, or would lock in a dry run).</summary>
    Away,
    /// <summary>Monitoring is suspended: system asleep or Bluetooth unavailable.</summary>
    Paused,
}

/// <summary>
/// Actions only the app shell can perform for the tray menu.
/// </summary>
public interface ITrayHost
{
    void ShowStatusWindow();
    void LockScreenNow();
    void ShowAbout();
    void Quit();

    /// <summary>Open Windows' Bluetooth settings, where the phone is paired.</summary>
    void OpenBluetoothSettings();
}

/// <summary>
/// One entry in the tray menu. The view renders these and calls <see cref="Invoke"/> on click.
/// </summary>
public sealed class TrayMenuItem
{
    private readonly Action? _invoke;

    /// <param name="key">Identifies the entry across rebuilds, for live updates; defaults to <paramref name="text"/>.</param>
    /// <param name="isListEntry">A device entry: new ones are added after the shown ones while the menu is open.</param>
    /// <param name="toolTip">Shown when hovering over the entry.</param>
    /// <param name="isDimmed">Shown in grey but still selectable (devices with rotating addresses, as on macOS).</param>
    public TrayMenuItem(string text, Action? invoke = null, bool isEnabled = true, bool isChecked = false,
        IReadOnlyList<TrayMenuItem>? children = null, string? key = null, bool isListEntry = false, string? toolTip = null,
        bool isDimmed = false)
    {
        Text = text;
        _invoke = invoke;
        IsEnabled = isEnabled;
        IsChecked = isChecked;
        Children = children ?? [];
        Key = key ?? text;
        IsListEntry = isListEntry;
        ToolTip = toolTip;
        IsDimmed = isDimmed;
    }

    /// <param name="key">Must be unique among its siblings.</param>
    public static TrayMenuItem Separator(string key) => new("", isEnabled: false, key: key) { IsSeparator = true };

    /// <summary>A disabled line of information.</summary>
    public static TrayMenuItem Label(string text, string? key = null) => new(text, isEnabled: false, key: key);

    /// <summary>Stable identity among siblings: the text for fixed entries, a fixed key for changing ones.</summary>
    public string Key { get; }

    public bool IsListEntry { get; }

    public string Text { get; }
    public bool IsEnabled { get; }
    public bool IsChecked { get; }
    public bool IsSeparator { get; private init; }
    public string? ToolTip { get; }
    public bool IsDimmed { get; }
    public IReadOnlyList<TrayMenuItem> Children { get; }

    public void Invoke() => _invoke?.Invoke();
}

/// <summary>
/// The tray icon's state, tooltip and menu, modelled on the macOS menu bar menu (AppDelegate.constructMenu).
/// Framework-neutral: the WinForms view rebuilds its menu from <see cref="BuildMenu"/> each time it opens.
/// </summary>
public sealed class TrayMenuViewModel
{
    /// <summary>Windows limits a tray tooltip to 127 characters.</summary>
    public const int MaxToolTipLength = 127;

    /// <summary>The most nearby devices listed in the Devices submenu.</summary>
    public const int MaxListedDevices = 20;

    private static readonly int[] RssiLevels = Enumerable.Range(0, 14).Select(i => -30 - 5 * i).ToArray();
    private static readonly int[] DelaySeconds = [2, 5, 15, 30, 60, 120, 300];
    private static readonly int[] TimeoutSeconds = [30, 60, 120, 300, 600];
    private static readonly int[] MinimumRssiLevels = Enumerable.Range(0, 12).Select(i => -40 - 5 * i).ToArray();

    private const string DoNotLockToolTip =
        "Missing advertisements only update device status. Sustained weak signals can still trigger distance-based locking.";

    private readonly BleService _ble;
    private readonly DeviceViewModel _devices;
    private readonly SettingsService _settings;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly AutomationViewModel _automation;
    private readonly ILaunchAtLogin _launchAtLogin;
    private readonly ITrayHost _host;
    private string? _saveError;

    public TrayMenuViewModel(BleService ble, DeviceViewModel devices, SettingsService settings, ProximityMonitor monitor,
        ProximityAutomationEngine engine, AutomationViewModel automation, ILaunchAtLogin launchAtLogin, ITrayHost host)
    {
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _automation = automation ?? throw new ArgumentNullException(nameof(automation));
        _launchAtLogin = launchAtLogin ?? throw new ArgumentNullException(nameof(launchAtLogin));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>
    /// The first menu line (macOS monitor status item): monitored device(s), signal and presence.
    /// </summary>
    public string StatusText
    {
        get
        {
            if (!_ble.IsBluetoothAvailable)
                return $"Bluetooth unavailable: {_ble.LastBluetoothError}";

            var monitored = _ble.GetMonitoredUuids();
            if (monitored.Count == 0)
                return "No device monitored";

            var nearby = _ble.GetNearbyDevices().ToDictionary(d => d.Uuid);
            var presence = PresenceSuffix();

            if (monitored.Count == 1)
            {
                var id = monitored.Single();
                return nearby.TryGetValue(id, out var device)
                    ? $"{NameOf(id)}: {device.Rssi} dBm{presence}"
                    : $"{NameOf(id)}: not detected{presence}";
            }

            var detected = monitored.Where(nearby.ContainsKey).Select(id => nearby[id].Rssi).ToList();
            return detected.Count == 0
                ? $"0/{monitored.Count} devices detected{presence}"
                : $"{detected.Count}/{monitored.Count} devices detected, strongest {detected.Max()} dBm{presence}";
        }
    }

    public string ToolTip
    {
        get
        {
            var text = $"BLE Unlock Win\n{StatusText}";
            return text.Length <= MaxToolTipLength ? text : text[..(MaxToolTipLength - 1)] + "…";
        }
    }

    public TrayIconState IconState =>
        !_ble.IsBluetoothAvailable || _monitor.IsSuspended ? TrayIconState.Paused
        : _ble.GetMonitoredUuids().Count == 0 ? TrayIconState.Idle
        : _monitor.ShouldLock ? TrayIconState.Away
        : TrayIconState.Present;

    /// <summary>
    /// Build the menu from the current state. Call each time the menu opens.
    /// </summary>
    public IReadOnlyList<TrayMenuItem> BuildMenu()
    {
        var settings = _settings.Settings;
        var items = new List<TrayMenuItem> { TrayMenuItem.Label(StatusText, key: "status") };

        if (_automation.IsDryRun)
            items.Add(TrayMenuItem.Label("Dry run: locking is simulated"));
        // Why it last locked, kept after the return (the status window also shows the latest action).
        if (!string.IsNullOrEmpty(_automation.LastLockText))
            items.Add(TrayMenuItem.Label(_automation.LastLockText, key: "last-lock"));
        if (_saveError != null)
            items.Add(TrayMenuItem.Label($"Could not save settings: {_saveError}", key: "save-error"));

        items.Add(new TrayMenuItem("Lock Screen Now", _host.LockScreenNow));
        items.Add(TrayMenuItem.Separator("separator-1"));
        items.Add(new TrayMenuItem("Devices", children: BuildDevices()));
        items.Add(new TrayMenuItem("Unlock Settings", children: BuildUnlockSettings(settings)));
        items.Add(new TrayMenuItem("Lock Settings", children: BuildLockSettings(settings)));
        items.Add(new TrayMenuItem("Delay to Lock", children: DelaySeconds.Select(s =>
            new TrayMenuItem(FormatDuration(s), () => Change(x => x.DelayToLock = s * 1000),
                isChecked: settings.DelayToLock == s * 1000)).ToList()));
        items.Add(new TrayMenuItem("No-Signal Timeout", children: BuildTimeouts(settings)));
        items.Add(new TrayMenuItem("Prevent Locking While PC Is in Use",
            () => Change(x => x.PreventLockWhileActive = !x.PreventLockWhileActive),
            isChecked: settings.PreventLockWhileActive));
        items.Add(new TrayMenuItem("When Away", children:
        [
            new TrayMenuItem("Lock the PC", () => Change(x => x.UnlockStrategy = UnlockStrategy.LockWorkstation),
                isChecked: settings.UnlockStrategy == UnlockStrategy.LockWorkstation),
            new TrayMenuItem("Turn Off the Display Only", () => Change(x => x.UnlockStrategy = UnlockStrategy.BlankScreen),
                isChecked: settings.UnlockStrategy == UnlockStrategy.BlankScreen),
        ]));
        // The screensaver and screen-off options only apply when the PC is locked, not when only the display goes off.
        var locks = settings.UnlockStrategy == UnlockStrategy.LockWorkstation;
        items.Add(new TrayMenuItem("Notify on Lock",
            () => Change(x => x.NotifyOnLock = !x.NotifyOnLock),
            isChecked: settings.NotifyOnLock));
        items.Add(new TrayMenuItem("Pause Media While Locked",
            () => Change(x => x.PauseMediaWhileLocked = !x.PauseMediaWhileLocked),
            isChecked: settings.PauseMediaWhileLocked));
        items.Add(new TrayMenuItem("Use Screensaver to Lock",
            () => Change(x => x.UseScreensaverToLock = !x.UseScreensaverToLock),
            isEnabled: locks, isChecked: settings.UseScreensaverToLock));
        items.Add(new TrayMenuItem("Turn Off Screen on Lock",
            () => Change(x => x.TurnOffScreenOnLock = !x.TurnOffScreenOnLock),
            isEnabled: locks && !settings.UseScreensaverToLock, isChecked: settings.TurnOffScreenOnLock));
        items.Add(new TrayMenuItem("Launch at Login", ToggleLaunchAtLogin, isChecked: _launchAtLogin.IsEnabled));
        items.Add(new TrayMenuItem("Minimum RSSI", children: BuildMinimumRssi(settings)));
        items.Add(TrayMenuItem.Separator("separator-2"));
        items.Add(new TrayMenuItem("Status Window…", _host.ShowStatusWindow));
        items.Add(new TrayMenuItem("About BLE Unlock Win", _host.ShowAbout));
        items.Add(TrayMenuItem.Separator("separator-3"));
        items.Add(new TrayMenuItem("Quit", _host.Quit));
        return items;
    }

    private List<TrayMenuItem> BuildDevices()
    {
        var items = new List<TrayMenuItem>();
        // As on macOS: pairing is what lets a phone's rotating addresses be recognised (PLAN §4 Risk 4).
        items.Add(new TrayMenuItem("Pair to Stabilize Random Address Tracking…", _host.OpenBluetoothSettings));
        items.Add(TrayMenuItem.Separator("separator-pair"));
        if (!_ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label($"Bluetooth unavailable: {_ble.LastBluetoothError}", key: "bluetooth-error"));

        var monitored = _ble.GetMonitoredUuids();
        var nearby = _ble.GetNearbyDevices();
        var nearbyIds = nearby.Select(d => d.Uuid).ToHashSet();

        // Monitored devices that aren't nearby stay listed (checked) so they can be removed.
        foreach (var id in monitored.Where(id => !nearbyIds.Contains(id)).OrderBy(NameOf))
            items.Add(new TrayMenuItem($"{WithDetails(NameOf(id), _ble.GetDeviceAddress(id), id)} (not detected)",
                () => SetMonitoring(id, false), isChecked: true, key: DeviceKey(id), isListEntry: true));

        // Weak devices are left out, as macOS does below its minimum RSSI, but monitored ones always stay listed.
        var minimum = _settings.Settings.MinimumRssi;
        var listed = nearby.Where(d => minimum is not { } min || d.Rssi >= min || monitored.Contains(d.Uuid));

        foreach (var device in listed.Take(MaxListedDevices))
        {
            var id = device.Uuid;
            var isMonitored = monitored.Contains(id);
            var label = string.IsNullOrWhiteSpace(device.Name)
                ? WithDetails(device.Address, address: null, id)
                : WithDetails(device.Name, device.Address, id);
            items.Add(new TrayMenuItem($"{label}  {device.Rssi} dBm", () => SetMonitoring(id, !isMonitored),
                isChecked: isMonitored, key: DeviceKey(id), isListEntry: true, isDimmed: !device.HasStableAddress));
        }

        if (nearby.Count == 0 && _ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label("Scanning…"));
        return items;
    }

    /// <summary>
    /// While set (the view sets it while Shift is held), device entries also show their address and ID, as
    /// macOS does while ⌥ is held.
    /// </summary>
    public bool ShowDeviceDetails { get; set; }

    // "Name (AA:BB:CC:DD:EE:FF) (id)" with details, else the name alone; the address is left out when it is the name.
    private string WithDetails(string name, string? address, Guid id)
    {
        if (!ShowDeviceDetails)
            return name;
        return address is null || address == name ? $"{name} ({id})" : $"{name} ({address}) ({id})";
    }

    /// <summary>Any/All only matter with two or more monitored devices; macOS greys them out until then.</summary>
    private bool DeviceLogicApplies => _ble.GetMonitoredUuids().Count > 1;

    private List<TrayMenuItem> BuildMinimumRssi(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new("No Minimum", () => Change(x => x.MinimumRssi = null), isChecked: settings.MinimumRssi is null),
        };
        items.AddRange(MinimumRssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => x.MinimumRssi = level), isChecked: settings.MinimumRssi == level)));
        return items;
    }

    private List<TrayMenuItem> BuildUnlockSettings(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new("Any Device", () => Change(x => x.UnlockDeviceLogic = UnlockDeviceLogic.AnyClose),
                isEnabled: DeviceLogicApplies, isChecked: settings.UnlockDeviceLogic == UnlockDeviceLogic.AnyClose),
            new("All Devices", () => Change(x => x.UnlockDeviceLogic = UnlockDeviceLogic.AllClose),
                isEnabled: DeviceLogicApplies, isChecked: settings.UnlockDeviceLogic == UnlockDeviceLogic.AllClose),
            TrayMenuItem.Separator("separator"),
            new("Disabled", () => Change(x => x.UnlockEnabled = false), isChecked: !settings.UnlockEnabled),
            TrayMenuItem.Label("Closer"),
        };
        // Unlock may not be weaker than the lock threshold.
        items.AddRange(RssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => { x.UnlockRssiThreshold = level; x.UnlockEnabled = true; }),
            isEnabled: level >= settings.LockRssiThreshold,
            isChecked: settings.UnlockEnabled && settings.UnlockRssiThreshold == level)));
        items.Add(TrayMenuItem.Label("Farther"));
        return items;
    }

    private List<TrayMenuItem> BuildLockSettings(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new("Any Device", () => Change(x => x.LockDeviceLogic = LockDeviceLogic.AnyAway),
                isEnabled: DeviceLogicApplies, isChecked: settings.LockDeviceLogic == LockDeviceLogic.AnyAway),
            new("All Devices", () => Change(x => x.LockDeviceLogic = LockDeviceLogic.AllAway),
                isEnabled: DeviceLogicApplies, isChecked: settings.LockDeviceLogic == LockDeviceLogic.AllAway),
            TrayMenuItem.Separator("separator"),
            TrayMenuItem.Label("Closer"),
        };
        // Lock may not be stronger than the unlock threshold.
        items.AddRange(RssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => { x.LockRssiThreshold = level; x.LockEnabled = true; }),
            isEnabled: level <= settings.UnlockRssiThreshold,
            isChecked: settings.LockEnabled && settings.LockRssiThreshold == level)));
        items.Add(TrayMenuItem.Label("Farther"));
        items.Add(new TrayMenuItem("Disabled", () => Change(x => x.LockEnabled = false), isChecked: !settings.LockEnabled));
        return items;
    }

    private List<TrayMenuItem> BuildTimeouts(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new("Do Not Lock", () => Change(x => x.LockOnSignalLoss = false), isChecked: !settings.LockOnSignalLoss,
                toolTip: DoNotLockToolTip),
        };
        items.AddRange(TimeoutSeconds.Select(s => new TrayMenuItem(FormatDuration(s),
            () => Change(x => { x.SignalTimeout = s * 1000; x.LockOnSignalLoss = true; }),
            isChecked: settings.LockOnSignalLoss && settings.SignalTimeout == s * 1000)));
        return items;
    }

    private static string FormatDuration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} seconds",
        60 => "1 minute",
        _ => $"{seconds / 60} minutes",
    };

    private static string DeviceKey(Guid id) => $"device:{id}";

    private string NameOf(Guid id) => _ble.GetDeviceName(id) ?? $"Device {id.ToString()[..8]}";

    private string PresenceSuffix() =>
        _monitor.MonitoredDevices.Count == 0 ? ""
        : _monitor.IsSuspended ? " · Paused"
        : _monitor.ShouldLock ? " · Away"
        : _monitor.Presence ? " · Present"
        : " · Not all present";

    private void SetMonitoring(Guid id, bool monitor) => _saveError = _devices.SetMonitoring(id, monitor);

    /// <summary>
    /// Apply a settings change to the saved settings and the running engine. The menu only offers valid
    /// combinations, so validation failing here is a bug.
    /// </summary>
    private void Change(Action<Settings> change)
    {
        var updated = _settings.Settings.Clone();
        change(updated);
        updated.Validate();

        _settings.UpdateSettings(updated);
        _engine.Configure(_settings.Settings);
        try
        {
            _settings.SaveSettings();
            _saveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _saveError = ex.Message;
        }
    }

    private void ToggleLaunchAtLogin()
    {
        try
        {
            _launchAtLogin.SetEnabled(!_launchAtLogin.IsEnabled);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _saveError = ex.Message;
        }
    }
}
