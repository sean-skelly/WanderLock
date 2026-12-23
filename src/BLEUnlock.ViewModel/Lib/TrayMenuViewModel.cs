namespace BLEUnlock.ViewModel;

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
/// <param name="key">Identifies the entry across rebuilds, for live updates; defaults to <paramref name="text"/>.</param>
/// <param name="isListEntry">A device entry: new ones are added after the shown ones while the menu is open.</param>
/// <param name="toolTip">Shown when hovering over the entry; empty for none.</param>
/// <param name="isDimmed">Shown in grey but still selectable (devices with rotating addresses, as on macOS).</param>
public sealed class TrayMenuItem(string text, Action? invoke = null, bool isEnabled = true, bool isChecked = false,
    IReadOnlyList<TrayMenuItem>? children = null, string? key = null, bool isListEntry = false, string toolTip = "",
    bool isDimmed = false)
{
    private readonly Action? _invoke = invoke;

    /// <param name="key">Must be unique among its siblings.</param>
    public static TrayMenuItem Separator(string key) => new("", isEnabled: false, key: key) { IsSeparator = true };

    /// <summary>A disabled line of information.</summary>
    public static TrayMenuItem Label(string text, string? key = null) => new(text, isEnabled: false, key: key);

    /// <summary>Stable identity among siblings: the text for fixed entries, a fixed key for changing ones.</summary>
    public string Key { get; } = key ?? text;

    public bool IsListEntry { get; } = isListEntry;

    public string Text { get; } = text;
    public bool IsEnabled { get; } = isEnabled;
    public bool IsChecked { get; } = isChecked;
    public bool IsSeparator { get; private init; }
    public string ToolTip { get; } = toolTip;
    public bool IsDimmed { get; } = isDimmed;
    public IReadOnlyList<TrayMenuItem> Children { get; } = children ?? [];

    public void Invoke() => _invoke?.Invoke();
}

/// <summary>
/// The tray icon's state, tooltip and menu, modelled on the macOS menu bar menu (AppDelegate.constructMenu).
/// Framework-neutral: the WinForms view rebuilds its menu from <see cref="BuildMenu"/> each time it opens.
/// </summary>
public sealed class TrayMenuViewModel(IBleService ble, DeviceViewModel devices, ISettingsService settings, ProximityMonitor monitor,
    AutomationViewModel automation, ILaunchAtLogin launchAtLogin, ITrayHost host, IStrings strings, UpdateChecker updates,
    IUnlockRequester unlock)
{
    /// <summary>Windows limits a tray tooltip to 127 characters.</summary>
    public const int MaxToolTipLength = 127;

    private static readonly int[] RssiLevels = [.. Enumerable.Range(0, 14).Select(i => -30 - 5 * i)];
    private static readonly int[] DelaySeconds = [2, 5, 15, 30, 60, 120, 300];
    private static readonly int[] TimeoutSeconds = [30, 60, 120, 300, 600];
    private static readonly int[] MinimumRssiLevels = [.. Enumerable.Range(0, 12).Select(i => -40 - 5 * i)];

    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly DeviceViewModel _devices = devices ?? throw new ArgumentNullException(nameof(devices));
    private readonly ISettingsService _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly AutomationViewModel _automation = automation ?? throw new ArgumentNullException(nameof(automation));
    private readonly ILaunchAtLogin _launchAtLogin = launchAtLogin ?? throw new ArgumentNullException(nameof(launchAtLogin));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly DeviceMenu _deviceMenu = new(ble, settings, strings);
    private readonly UpdateChecker _updates = updates ?? throw new ArgumentNullException(nameof(updates));
    private readonly IUnlockRequester _unlock = unlock ?? throw new ArgumentNullException(nameof(unlock));
    private string? _saveError; // null: nothing to show

    /// <summary>
    /// The first menu line (macOS monitor status item): monitored device(s), signal and presence.
    /// </summary>
    public string StatusText
    {
        get
        {
            if (!_ble.IsBluetoothAvailable)
                return _strings.DescribeBluetoothError(_ble.LastBluetoothError);

            var monitored = _ble.GetMonitoredUuids();
            if (monitored.Count == 0)
                return _strings[Text.DeviceNotSet];

            var nearby = _ble.GetNearbyDevices().ToDictionary(d => d.Uuid);
            var presence = PresenceSuffix();

            if (monitored.Count == 1)
            {
                var id = monitored.Single();
                return nearby.TryGetValue(id, out var device)
                    ? _strings.Format(Text.MonitorStatusDeviceDetected, _deviceMenu.NameOf(id), device.Rssi, presence)
                    : _strings.Format(Text.MonitorStatusDeviceNotDetected, _deviceMenu.NameOf(id), _strings[Text.NotDetected]) + presence;
            }

            var detected = monitored.Where(nearby.ContainsKey).Select(id => nearby[id].Rssi).ToList();
            return detected.Count == 0
                ? _strings.Format(Text.MonitorStatusNotDetected, 0, monitored.Count) + presence
                : _strings.Format(Text.MonitorStatusStrongestDetected, detected.Count, monitored.Count, detected.Max()) + presence;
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
        : NotSeenSinceWake ? TrayIconState.Paused
        : TrayIconState.Present;

    /// <summary>After a wake, nothing yet counts as close and a device hasn't been seen: its presence is unknown.</summary>
    private bool NotSeenSinceWake => !_monitor.Presence && _monitor.HasUnseenDevices;

    /// <summary>
    /// Build the menu from the current state. Call each time the menu opens.
    /// </summary>
    public IReadOnlyList<TrayMenuItem> BuildMenu()
    {
        var settings = _settings.Settings;
        var items = new List<TrayMenuItem> { TrayMenuItem.Label(StatusText, key: "status") };

        if (_automation.IsDryRun)
            items.Add(TrayMenuItem.Label(_strings[Text.DryRunLabel]));
        // Why it last locked, kept after the return; then what happened since ("Would unlock the PC" in a dry run).
        if (!string.IsNullOrEmpty(_automation.LastLockText))
            items.Add(TrayMenuItem.Label(_automation.LastLockText, key: "last-lock"));
        if (!string.IsNullOrEmpty(_automation.LastActionText) && !_automation.LastActionIsLock)
            items.Add(TrayMenuItem.Label(_automation.LastActionText, key: "last-action"));
        if (_saveError is not null)
            items.Add(TrayMenuItem.Label(_strings.Format(Text.SaveFailed, _saveError), key: "save-error"));

        items.Add(new TrayMenuItem(_strings[Text.LockNow], _host.LockScreenNow));
        items.Add(TrayMenuItem.Separator("separator-1"));
        items.Add(new TrayMenuItem(_strings[Text.Device], key: "devices", children: _deviceMenu.Build(SetMonitoring, _host.OpenBluetoothSettings, ShowDeviceDetails)));
        items.Add(new TrayMenuItem(_strings[Text.UnlockSettings], children: BuildUnlockSettings(settings)));
        items.Add(new TrayMenuItem(_strings[Text.LockSettings], children: BuildLockSettings(settings)));
        items.Add(new TrayMenuItem(_strings[Text.LockDelay], children: [.. DelaySeconds.Select(s =>
            new TrayMenuItem(FormatDuration(s), () => Change(x => x.DelayToLock = s * 1000),
                isChecked: settings.DelayToLock == s * 1000))]));
        items.Add(new TrayMenuItem(_strings[Text.Timeout], children: BuildTimeouts(settings)));
        items.Add(new TrayMenuItem(_strings[Text.PreventLockWhilePcActive],
            () => Change(x => x.PreventLockWhileActive = !x.PreventLockWhileActive),
            isChecked: settings.PreventLockWhileActive));
        items.Add(new TrayMenuItem(_strings[Text.WakeOnProximity],
            () => Change(x => x.WakeOnProximity = !x.WakeOnProximity),
            isChecked: settings.WakeOnProximity));
        items.Add(new TrayMenuItem(_strings[Text.WakeSettings], children:
        [
            new TrayMenuItem(_strings[Text.WakeWithoutUnlocking],
                () => Change(x => x.WakeWithoutUnlocking = !x.WakeWithoutUnlocking),
                isChecked: settings.WakeWithoutUnlocking),
        ]));
        items.Add(new TrayMenuItem(_strings[Text.OtherLockUnlock], children:
        [
            OtherLockChoice(settings, OtherLockUnlock.AwayAndBack, _strings[Text.OtherLockAwayAndBack]),
            OtherLockChoice(settings, OtherLockUnlock.ScreenWake, _strings[Text.OtherLockScreenWake]),
            OtherLockChoice(settings, OtherLockUnlock.AfterDelay,
                _strings.Format(Text.OtherLockAfterDelay, (int)ProximityUnlocker.OtherLockGrace.TotalSeconds)),
        ]));
        items.Add(new TrayMenuItem(_strings[Text.WhenAway], children:
        [
            new TrayMenuItem(_strings[Text.WhenAwayLock], () => Change(x => x.UnlockStrategy = UnlockStrategy.LockWorkstation),
                isChecked: settings.UnlockStrategy == UnlockStrategy.LockWorkstation),
            new TrayMenuItem(_strings[Text.WhenAwayDisplayOff], () => Change(x => x.UnlockStrategy = UnlockStrategy.BlankScreen),
                isChecked: settings.UnlockStrategy == UnlockStrategy.BlankScreen),
        ]));
        // The screensaver and screen-off options only apply when the PC is locked, not when only the display goes off.
        var locks = settings.UnlockStrategy.LocksSession();
        items.Add(new TrayMenuItem(_strings[Text.NotifyOnLock],
            () => Change(x => x.NotifyOnLock = !x.NotifyOnLock),
            isChecked: settings.NotifyOnLock));
        items.Add(new TrayMenuItem(_strings[Text.PauseMedia],
            () => Change(x => x.PauseMediaWhileLocked = !x.PauseMediaWhileLocked),
            isChecked: settings.PauseMediaWhileLocked));
        items.Add(new TrayMenuItem(_strings[Text.UseScreensaverToLock],
            () => Change(x => x.UseScreensaverToLock = !x.UseScreensaverToLock),
            isEnabled: locks, isChecked: settings.UseScreensaverToLock));
        items.Add(new TrayMenuItem(_strings[Text.SleepDisplay],
            () => Change(x => x.TurnOffScreenOnLock = !x.TurnOffScreenOnLock),
            isEnabled: locks && !settings.UseScreensaverToLock, isChecked: settings.TurnOffScreenOnLock));
        items.Add(new TrayMenuItem(_strings[Text.SetPassword], _host.ShowSetPassword));
        items.Add(new TrayMenuItem(_strings[Text.MinimumRssi], children: BuildMinimumRssi(settings)));
        if (_updates.IsEnabled)
            items.Add(new TrayMenuItem(_updates.PendingUpdate is null ? _strings[Text.Updates] : _strings[Text.UpdatesAvailable], key: "updates", children:
            [
                new TrayMenuItem(_strings[Text.AutomaticallyCheckForUpdates], () => Change(x => x.AutoCheckUpdates = !x.AutoCheckUpdates),
                    isChecked: settings.AutoCheckUpdates),
                new TrayMenuItem(_strings[Text.CheckForUpdates], () => _ = CheckForUpdatesAsync()),
            ]));
        // About the app itself rather than locking: installing the plug-in, starting with Windows, About.
        items.Add(TrayMenuItem.Separator("separator-2"));
        if (_unlock.IsAvailable)
        {
            // Installed by an older copy of the app: installing again puts this copy's plug-in in its place.
            if (_unlock.NeedsUpdate)
                items.Add(new TrayMenuItem(_strings[Text.UpdateUnlockSupport], _host.InstallUnlockSupport));
            items.Add(new TrayMenuItem(_strings[Text.RemoveUnlockSupport], _host.RemoveUnlockSupport));
        }
        else
        {
            items.Add(new TrayMenuItem(_strings[Text.InstallUnlockSupport], _host.InstallUnlockSupport));
        }
        items.Add(new TrayMenuItem(_strings[Text.LaunchAtLogin], ToggleLaunchAtLogin, isChecked: _launchAtLogin.IsEnabled));
        items.Add(new TrayMenuItem(_strings[Text.About], _host.ShowAbout));
        items.Add(TrayMenuItem.Separator("separator-3"));
        items.Add(new TrayMenuItem(_strings[Text.Quit], _host.Quit));
        return items;
    }

    /// <summary>
    /// Check for Updates… (macOS <c>checkForUpdates</c>): always asks GitHub, then shows the result.
    /// </summary>
    public async Task CheckForUpdatesAsync()
    {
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

    /// <summary>
    /// While set (the view sets it while Shift is held), device entries also show their address and ID, as
    /// macOS does while ⌥ is held.
    /// </summary>
    public bool ShowDeviceDetails { get; set; }

    /// <summary>Any/All only matter with two or more monitored devices; macOS greys them out until then.</summary>
    private bool DeviceLogicApplies => _ble.GetMonitoredUuids().Count > 1;

    private List<TrayMenuItem> BuildMinimumRssi(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings[Text.NoMinimum], () => Change(x => x.MinimumRssi = null), isChecked: settings.MinimumRssi is null),
        };
        items.AddRange(MinimumRssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => x.MinimumRssi = level), isChecked: settings.MinimumRssi == level)));
        return items;
    }

    private List<TrayMenuItem> BuildUnlockSettings(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings[Text.AnyShort], () => Change(x => x.UnlockDeviceLogic = UnlockDeviceLogic.AnyClose),
                isEnabled: DeviceLogicApplies, isChecked: settings.UnlockDeviceLogic == UnlockDeviceLogic.AnyClose),
            new(_strings[Text.AllShort], () => Change(x => x.UnlockDeviceLogic = UnlockDeviceLogic.AllClose),
                isEnabled: DeviceLogicApplies, isChecked: settings.UnlockDeviceLogic == UnlockDeviceLogic.AllClose),
            TrayMenuItem.Separator("separator"),
            new(_strings[Text.Disabled], () => Change(x => x.UnlockEnabled = false), isChecked: !settings.UnlockEnabled),
            TrayMenuItem.Label(_strings[Text.Closer]),
        };
        // Unlock may not be weaker than the lock threshold.
        items.AddRange(RssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => { x.UnlockRssiThreshold = level; x.UnlockEnabled = true; }),
            isEnabled: level >= settings.LockRssiThreshold,
            isChecked: settings.UnlockEnabled && settings.UnlockRssiThreshold == level)));
        items.Add(TrayMenuItem.Label(_strings[Text.Farther]));
        return items;
    }

    private List<TrayMenuItem> BuildLockSettings(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings[Text.AnyShort], () => Change(x => x.LockDeviceLogic = LockDeviceLogic.AnyAway),
                isEnabled: DeviceLogicApplies, isChecked: settings.LockDeviceLogic == LockDeviceLogic.AnyAway),
            new(_strings[Text.AllShort], () => Change(x => x.LockDeviceLogic = LockDeviceLogic.AllAway),
                isEnabled: DeviceLogicApplies, isChecked: settings.LockDeviceLogic == LockDeviceLogic.AllAway),
            TrayMenuItem.Separator("separator"),
            TrayMenuItem.Label(_strings[Text.Closer]),
        };
        // Lock may not be stronger than the unlock threshold.
        items.AddRange(RssiLevels.Select(level => new TrayMenuItem($"{level} dBm",
            () => Change(x => { x.LockRssiThreshold = level; x.LockEnabled = true; }),
            isEnabled: level <= settings.UnlockRssiThreshold,
            isChecked: settings.LockEnabled && settings.LockRssiThreshold == level)));
        items.Add(TrayMenuItem.Label(_strings[Text.Farther]));
        items.Add(new TrayMenuItem(_strings[Text.Disabled], () => Change(x => x.LockEnabled = false), isChecked: !settings.LockEnabled));
        return items;
    }

    private List<TrayMenuItem> BuildTimeouts(Settings settings)
    {
        var items = new List<TrayMenuItem>
        {
            new(_strings[Text.DoNotLock], () => Change(x => x.LockOnSignalLoss = false), isChecked: !settings.LockOnSignalLoss,
                toolTip: _strings[Text.DoNotLockHelp]),
        };
        items.AddRange(TimeoutSeconds.Select(s => new TrayMenuItem(FormatDuration(s),
            () => Change(x => { x.SignalTimeout = s * 1000; x.LockOnSignalLoss = true; }),
            isChecked: settings.LockOnSignalLoss && settings.SignalTimeout == s * 1000)));
        return items;
    }

#pragma warning disable IDE0055 // aligned by hand
    private string FormatDuration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} {_strings[Text.Seconds]}",
        60   => $"1 {_strings[Text.Minute]}",
        _    => $"{seconds / 60} {_strings[Text.Minutes]}",
    };
#pragma warning restore IDE0055

    private string PresenceSuffix() =>
        _monitor.MonitoredDevices.Count == 0 ? ""
        : _monitor.IsSuspended ? " · " + _strings[Text.PresencePaused]
        : _monitor.ShouldLock ? " · " + _strings[Text.PresenceAway]
        : _monitor.Presence ? " · " + _strings[Text.PresencePresent]
        : NotSeenSinceWake ? " · " + _strings[Text.PresenceNotSeenSinceWake]
        : " · " + _strings[Text.PresenceNotAll];

    private void SetMonitoring(Guid id, bool monitor) =>
        _saveError = _devices.SetMonitoring(id, monitor, out var error) ? null : error;

    /// <summary>One choice of when a Win+L or idle lock is undone (PLAN §6 decision 15).</summary>
    private TrayMenuItem OtherLockChoice(Settings settings, OtherLockUnlock choice, string text) =>
        new(text, () => Change(x => x.OtherLockUnlock = choice),
            isChecked: settings.OtherLockUnlock == choice);

    /// <summary>
    /// Change a setting; <see cref="SettingsBinding"/> applies it to the running services. The menu only offers
    /// valid combinations, so validation failing here is a bug.
    /// </summary>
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
            _saveError = null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _saveError = ex.Message;
        }
    }
}
