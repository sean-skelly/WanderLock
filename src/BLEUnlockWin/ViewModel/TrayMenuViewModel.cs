using System.IO;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Localization;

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

    /// <summary>Set Password…: ask for the Windows password and store it (macOS <c>askPassword</c>).</summary>
    void ShowSetPassword();

    /// <summary>Install the sign-in plug-in, from an elevated copy of the app (one UAC prompt).</summary>
    void InstallUnlockSupport();

    /// <summary>Remove the sign-in plug-in, from an elevated copy of the app.</summary>
    void RemoveUnlockSupport();

    /// <summary>Show the result of Check for Updates… (macOS: an alert with Download / Open Releases).</summary>
    void ShowUpdateResult(UpdateCheckResult result);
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

    private readonly IBleService _ble;
    private readonly DeviceViewModel _devices;
    private readonly ISettingsService _settings;
    private readonly ProximityMonitor _monitor;
    private readonly AutomationViewModel _automation;
    private readonly ILaunchAtLogin _launchAtLogin;
    private readonly ITrayHost _host;
    private readonly IStrings _strings;
    private readonly UpdateChecker? _updates;
    private readonly IUnlockRequester? _unlock;
    private string? _saveError;

    public TrayMenuViewModel(IBleService ble, DeviceViewModel devices, ISettingsService settings, ProximityMonitor monitor,
        AutomationViewModel automation, ILaunchAtLogin launchAtLogin, ITrayHost host, IStrings strings, UpdateChecker? updates = null,
        IUnlockRequester? unlock = null)
    {
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _automation = automation ?? throw new ArgumentNullException(nameof(automation));
        _launchAtLogin = launchAtLogin ?? throw new ArgumentNullException(nameof(launchAtLogin));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        _updates = updates;
        _unlock = unlock;
    }

    /// <summary>
    /// The first menu line (macOS monitor status item): monitored device(s), signal and presence.
    /// </summary>
    public string StatusText
    {
        get
        {
            if (!_ble.IsBluetoothAvailable)
                return BluetoothErrorText.Describe(_strings, _ble.LastBluetoothError);

            var monitored = _ble.GetMonitoredUuids();
            if (monitored.Count == 0)
                return _strings.T("device_not_set");

            var nearby = _ble.GetNearbyDevices().ToDictionary(d => d.Uuid);
            var presence = PresenceSuffix();

            if (monitored.Count == 1)
            {
                var id = monitored.Single();
                return nearby.TryGetValue(id, out var device)
                    ? _strings.T("monitor_status_device_detected", NameOf(id), device.Rssi, presence)
                    : _strings.T("monitor_status_device_not_detected", NameOf(id), _strings.T("not_detected")) + presence;
            }

            var detected = monitored.Where(nearby.ContainsKey).Select(id => nearby[id].Rssi).ToList();
            return detected.Count == 0
                ? _strings.T("monitor_status_not_detected", 0, monitored.Count) + presence
                : _strings.T("monitor_status_strongest_detected", detected.Count, monitored.Count, detected.Max()) + presence;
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
            items.Add(TrayMenuItem.Label(_strings.T("dry_run_label")));
        // Why it last locked, kept after the return (the status window also shows the latest action).
        if (!string.IsNullOrEmpty(_automation.LastLockText))
            items.Add(TrayMenuItem.Label(_automation.LastLockText, key: "last-lock"));
        if (_saveError != null)
            items.Add(TrayMenuItem.Label(_strings.T("save_failed", _saveError), key: "save-error"));

        items.Add(new TrayMenuItem(_strings.T("lock_now"), _host.LockScreenNow));
        items.Add(TrayMenuItem.Separator("separator-1"));
        items.Add(new TrayMenuItem(_strings.T("device"), key: "devices", children: BuildDevices()));
        items.Add(new TrayMenuItem(_strings.T("unlock_settings"), children: BuildUnlockSettings(settings)));
        items.Add(new TrayMenuItem(_strings.T("lock_settings"), children: BuildLockSettings(settings)));
        items.Add(new TrayMenuItem(_strings.T("lock_delay"), children: DelaySeconds.Select(s =>
            new TrayMenuItem(FormatDuration(s), () => Change(x => x.DelayToLock = s * 1000),
                isChecked: settings.DelayToLock == s * 1000)).ToList()));
        items.Add(new TrayMenuItem(_strings.T("timeout"), children: BuildTimeouts(settings)));
        items.Add(new TrayMenuItem(_strings.T("prevent_lock_while_pc_active"),
            () => Change(x => x.PreventLockWhileActive = !x.PreventLockWhileActive),
            isChecked: settings.PreventLockWhileActive));
        items.Add(new TrayMenuItem(_strings.T("wake_on_proximity"),
            () => Change(x => x.WakeOnProximity = !x.WakeOnProximity),
            isChecked: settings.WakeOnProximity));
        items.Add(new TrayMenuItem(_strings.T("wake_settings"), children:
        [
            new TrayMenuItem(_strings.T("wake_without_unlocking"),
                () => Change(x => x.WakeWithoutUnlocking = !x.WakeWithoutUnlocking),
                isChecked: settings.WakeWithoutUnlocking),
        ]));
        items.Add(new TrayMenuItem(_strings.T("other_lock_unlock"), children:
        [
            OtherLockChoice(settings, OtherLockUnlock.AwayAndBack, _strings.T("other_lock_away_and_back")),
            OtherLockChoice(settings, OtherLockUnlock.ScreenWake, _strings.T("other_lock_screen_wake")),
            OtherLockChoice(settings, OtherLockUnlock.AfterDelay,
                _strings.T("other_lock_after_delay", (int)ProximityUnlocker.OtherLockGrace.TotalSeconds)),
        ]));
        items.Add(new TrayMenuItem(_strings.T("when_away"), children:
        [
            new TrayMenuItem(_strings.T("when_away_lock"), () => Change(x => x.UnlockStrategy = UnlockStrategy.LockWorkstation),
                isChecked: settings.UnlockStrategy == UnlockStrategy.LockWorkstation),
            new TrayMenuItem(_strings.T("when_away_display_off"), () => Change(x => x.UnlockStrategy = UnlockStrategy.BlankScreen),
                isChecked: settings.UnlockStrategy == UnlockStrategy.BlankScreen),
        ]));
        // The screensaver and screen-off options only apply when the PC is locked, not when only the display goes off.
        var locks = settings.UnlockStrategy == UnlockStrategy.LockWorkstation;
        items.Add(new TrayMenuItem(_strings.T("notify_on_lock"),
            () => Change(x => x.NotifyOnLock = !x.NotifyOnLock),
            isChecked: settings.NotifyOnLock));
        items.Add(new TrayMenuItem(_strings.T("pause_media"),
            () => Change(x => x.PauseMediaWhileLocked = !x.PauseMediaWhileLocked),
            isChecked: settings.PauseMediaWhileLocked));
        items.Add(new TrayMenuItem(_strings.T("use_screensaver_to_lock"),
            () => Change(x => x.UseScreensaverToLock = !x.UseScreensaverToLock),
            isEnabled: locks, isChecked: settings.UseScreensaverToLock));
        items.Add(new TrayMenuItem(_strings.T("sleep_display"),
            () => Change(x => x.TurnOffScreenOnLock = !x.TurnOffScreenOnLock),
            isEnabled: locks && !settings.UseScreensaverToLock, isChecked: settings.TurnOffScreenOnLock));
        items.Add(new TrayMenuItem(_strings.T("set_password"), _host.ShowSetPassword));
        if (_unlock != null)
            items.Add(_unlock.IsAvailable
                ? new TrayMenuItem(_strings.T("remove_unlock_support"), _host.RemoveUnlockSupport)
                : new TrayMenuItem(_strings.T("install_unlock_support"), _host.InstallUnlockSupport));
        items.Add(new TrayMenuItem(_strings.T("launch_at_login"), ToggleLaunchAtLogin, isChecked: _launchAtLogin.IsEnabled));
        items.Add(new TrayMenuItem(_strings.T("minimum_rssi"), children: BuildMinimumRssi(settings)));
        if (_updates is { IsEnabled: true } updates)
            items.Add(new TrayMenuItem(updates.PendingUpdate is null ? _strings.T("updates") : _strings.T("updates_available"), key: "updates", children:
            [
                new TrayMenuItem(_strings.T("automatically_check_for_updates"), () => Change(x => x.AutoCheckUpdates = !x.AutoCheckUpdates),
                    isChecked: settings.AutoCheckUpdates),
                new TrayMenuItem(_strings.T("check_for_updates"), () => _ = CheckForUpdatesAsync()),
            ]));
        items.Add(TrayMenuItem.Separator("separator-2"));
        items.Add(new TrayMenuItem(_strings.T("status_window"), _host.ShowStatusWindow));
        items.Add(new TrayMenuItem(_strings.T("about"), _host.ShowAbout));
        items.Add(TrayMenuItem.Separator("separator-3"));
        items.Add(new TrayMenuItem(_strings.T("quit"), _host.Quit));
        return items;
    }

    /// <summary>
    /// Check for Updates… (macOS <c>checkForUpdates</c>): always asks GitHub, then shows the result.
    /// </summary>
    public async Task CheckForUpdatesAsync()
    {
        if (_updates is null)
            return;
        UpdateCheckResult result;
        try
        {
            result = await _updates.CheckNowAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The check worked but its result couldn't be saved.
            result = new UpdateCheckResult(UpdateCheckStatus.Failed, Error: ex.Message);
        }
        _host.ShowUpdateResult(result);
    }

    private List<TrayMenuItem> BuildDevices()
    {
        var items = new List<TrayMenuItem>();
        // As on macOS: pairing is what lets a phone's rotating addresses be recognised (PLAN §4 Risk 4).
        items.Add(new TrayMenuItem(_strings.T("pair_for_mac_hint"), _host.OpenBluetoothSettings));
        items.Add(TrayMenuItem.Separator("separator-pair"));
        if (!_ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label(BluetoothErrorText.Describe(_strings, _ble.LastBluetoothError), key: "bluetooth-error"));

        var monitored = _ble.GetMonitoredUuids();
        var nearby = _ble.GetNearbyDevices();
        var nearbyIds = nearby.Select(d => d.Uuid).ToHashSet();

        // Monitored devices that aren't nearby stay listed (checked) so they can be removed.
        foreach (var id in monitored.Where(id => !nearbyIds.Contains(id)).OrderBy(NameOf))
            items.Add(new TrayMenuItem($"{WithDetails(NameOf(id), _ble.GetDeviceAddress(id), id)} ({_strings.T("not_detected")})",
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
            items.Add(TrayMenuItem.Label(_strings.T("scanning")));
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
            new(_strings.T("no_minimum"), () => Change(x => x.MinimumRssi = null), isChecked: settings.MinimumRssi is null),
        };
        items.AddRange(MinimumRssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => x.MinimumRssi = level), isChecked: settings.MinimumRssi == level)));
        return items;
    }

    private List<TrayMenuItem> BuildUnlockSettings(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings.T("any_short"), () => Change(x => x.UnlockDeviceLogic = UnlockDeviceLogic.AnyClose),
                isEnabled: DeviceLogicApplies, isChecked: settings.UnlockDeviceLogic == UnlockDeviceLogic.AnyClose),
            new(_strings.T("all_short"), () => Change(x => x.UnlockDeviceLogic = UnlockDeviceLogic.AllClose),
                isEnabled: DeviceLogicApplies, isChecked: settings.UnlockDeviceLogic == UnlockDeviceLogic.AllClose),
            TrayMenuItem.Separator("separator"),
            new(_strings.T("disabled"), () => Change(x => x.UnlockEnabled = false), isChecked: !settings.UnlockEnabled),
            TrayMenuItem.Label(_strings.T("closer")),
        };
        // Unlock may not be weaker than the lock threshold.
        items.AddRange(RssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => { x.UnlockRssiThreshold = level; x.UnlockEnabled = true; }),
            isEnabled: level >= settings.LockRssiThreshold,
            isChecked: settings.UnlockEnabled && settings.UnlockRssiThreshold == level)));
        items.Add(TrayMenuItem.Label(_strings.T("farther")));
        return items;
    }

    private List<TrayMenuItem> BuildLockSettings(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings.T("any_short"), () => Change(x => x.LockDeviceLogic = LockDeviceLogic.AnyAway),
                isEnabled: DeviceLogicApplies, isChecked: settings.LockDeviceLogic == LockDeviceLogic.AnyAway),
            new(_strings.T("all_short"), () => Change(x => x.LockDeviceLogic = LockDeviceLogic.AllAway),
                isEnabled: DeviceLogicApplies, isChecked: settings.LockDeviceLogic == LockDeviceLogic.AllAway),
            TrayMenuItem.Separator("separator"),
            TrayMenuItem.Label(_strings.T("closer")),
        };
        // Lock may not be stronger than the unlock threshold.
        items.AddRange(RssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => { x.LockRssiThreshold = level; x.LockEnabled = true; }),
            isEnabled: level <= settings.UnlockRssiThreshold,
            isChecked: settings.LockEnabled && settings.LockRssiThreshold == level)));
        items.Add(TrayMenuItem.Label(_strings.T("farther")));
        items.Add(new TrayMenuItem(_strings.T("disabled"), () => Change(x => x.LockEnabled = false), isChecked: !settings.LockEnabled));
        return items;
    }

    private List<TrayMenuItem> BuildTimeouts(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings.T("do_not_lock"), () => Change(x => x.LockOnSignalLoss = false), isChecked: !settings.LockOnSignalLoss,
                toolTip: _strings.T("do_not_lock_help")),
        };
        items.AddRange(TimeoutSeconds.Select(s => new TrayMenuItem(FormatDuration(s),
            () => Change(x => { x.SignalTimeout = s * 1000; x.LockOnSignalLoss = true; }),
            isChecked: settings.LockOnSignalLoss && settings.SignalTimeout == s * 1000)));
        return items;
    }

    private string FormatDuration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} {_strings.T("seconds")}",
        60 => $"1 {_strings.T("minute")}",
        _ => $"{seconds / 60} {_strings.T("minutes")}",
    };

    private static string DeviceKey(Guid id) => $"device:{id}";

    private string NameOf(Guid id) => _ble.GetDeviceName(id) ?? _strings.T("device_unnamed", id.ToString()[..8]);

    private string PresenceSuffix() =>
        _monitor.MonitoredDevices.Count == 0 ? ""
        : _monitor.IsSuspended ? " · " + _strings.T("presence_paused")
        : _monitor.ShouldLock ? " · " + _strings.T("presence_away")
        : _monitor.Presence ? " · " + _strings.T("presence_present")
        : " · " + _strings.T("presence_not_all");

    private void SetMonitoring(Guid id, bool monitor) => _saveError = _devices.SetMonitoring(id, monitor);

    /// <summary>
    /// Change a setting; <see cref="SettingsBinding"/> applies it to the running services. The menu only offers
    /// valid combinations, so validation failing here is a bug.
    /// </summary>
    /// <summary>One choice of when a Win+L or idle lock is undone (PLAN §6 decision 15).</summary>
    private TrayMenuItem OtherLockChoice(Settings settings, OtherLockUnlock choice, string text) =>
        new(text, () => Change(x => x.OtherLockUnlock = choice),
            isChecked: settings.OtherLockUnlock == choice);

    private void Change(Action<Settings> change)
    {
        try
        {
            _settings.Change(change);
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
