namespace WanderLock.ViewModel;

/// <summary>
/// The tray menu's entries for when the devices count as away and as back: the two signal levels, how long a weak signal
/// has to last, and how long none at all. Each line shows the value chosen.
/// </summary>
public sealed class SignalMenu(IBleService ble, SettingsEditor settings, IStrings strings)
{
    private static readonly int[] Levels = [.. Enumerable.Range(0, 14).Select(i => -30 - 5 * i)];
    private static readonly int[] DelaySeconds = [2, 5, 15, 30, 60, 120, 300];
    private static readonly int[] TimeoutSeconds = [30, 60, 120, 300, 600];

    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly SettingsEditor _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));

    /// <summary>Build the entries from the current state.</summary>
    public IReadOnlyList<TrayMenuItem> Build() => [AwayBelow(), BackAbove(), AwayAfter(), NoSignalTimeout()];

    /// <summary>Any or all only matters, and is only shown, with two or more monitored devices.</summary>
    private bool HasSeveralDevices => _ble.GetMonitoredUuids().Count > 1;

    private TrayMenuItem AwayBelow()
    {
        var current = _settings.Current;
        var anyDevice = current.AwayDeviceRule == AwayDeviceRule.AnyAway;
        var line = !HasSeveralDevices ? Text.AwayBelow : anyDevice ? Text.AwayBelowAny : Text.AwayBelowAll;
        return new TrayMenuItem(_strings.Format(line, current.AwayRssiThreshold), key: "away-below", children:
        [
            .. AnyOrAll(anyDevice, any => _settings.Change(s => s.AwayDeviceRule = any ? AwayDeviceRule.AnyAway : AwayDeviceRule.AllAway)),
            // Away may not be stronger than back.
            .. LevelChoices(current.AwayRssiThreshold, level => level <= current.BackRssiThreshold,
                level => _settings.Change(s => s.AwayRssiThreshold = level)),
        ]);
    }

    private TrayMenuItem BackAbove()
    {
        var current = _settings.Current;
        var anyDevice = current.BackDeviceRule == BackDeviceRule.AnyClose;
        var line = !HasSeveralDevices ? Text.BackAbove : anyDevice ? Text.BackAboveAny : Text.BackAboveAll;
        return new TrayMenuItem(_strings.Format(line, current.BackRssiThreshold), key: "back-above", children:
        [
            .. AnyOrAll(anyDevice, any => _settings.Change(s => s.BackDeviceRule = any ? BackDeviceRule.AnyClose : BackDeviceRule.AllClose)),
            // Back may not be weaker than away.
            .. LevelChoices(current.BackRssiThreshold, level => level >= current.AwayRssiThreshold,
                level => _settings.Change(s => s.BackRssiThreshold = level)),
        ]);
    }

    private IEnumerable<TrayMenuItem> AnyOrAll(bool anyDevice, Action<bool> choose) => !HasSeveralDevices ? [] :
    [
        new TrayMenuItem(_strings[Text.AnyDevice], () => choose(true), isChecked: anyDevice),
        new TrayMenuItem(_strings[Text.AllDevices], () => choose(false), isChecked: !anyDevice),
        TrayMenuItem.Separator("separator-levels"),
    ];

    private IEnumerable<TrayMenuItem> LevelChoices(int current, Func<int, bool> isAllowed, Action<int> choose) =>
    [
        TrayMenuItem.Label(_strings[Text.Closer]),
        .. Levels.Select(level => new TrayMenuItem($"{level} dBm", () => choose(level), isEnabled: isAllowed(level),
            isChecked: level == current)),
        TrayMenuItem.Label(_strings[Text.Farther]),
    ];

    private TrayMenuItem AwayAfter()
    {
        var delay = _settings.Current.AwayAfter;
        return new TrayMenuItem(_strings.Format(Text.AwayAfter, FormatDuration(delay / 1000)), key: "away-after", children:
        [
            .. DelaySeconds.Select(seconds => new TrayMenuItem(FormatDuration(seconds),
                () => _settings.Change(s => s.AwayAfter = seconds * 1000), isChecked: delay == seconds * 1000)),
        ]);
    }

    private TrayMenuItem NoSignalTimeout()
    {
        var current = _settings.Current;
        var chosen = current.LockOnSignalLoss ? FormatDuration(current.SignalTimeout / 1000) : _strings[Text.DoNotLock];
        return new TrayMenuItem(_strings.Format(Text.NoSignalTimeout, chosen), key: "no-signal-timeout", children:
        [
            new TrayMenuItem(_strings[Text.DoNotLock], () => _settings.Change(s => s.LockOnSignalLoss = false),
                isChecked: !current.LockOnSignalLoss, toolTip: _strings[Text.DoNotLockHelp]),
            .. TimeoutSeconds.Select(seconds => new TrayMenuItem(FormatDuration(seconds),
                () => _settings.Change(s => (s.SignalTimeout, s.LockOnSignalLoss) = (seconds * 1000, true)),
                isChecked: current.LockOnSignalLoss && current.SignalTimeout == seconds * 1000)),
        ]);
    }

#pragma warning disable IDE0055 // aligned by hand
    private string FormatDuration(int seconds) => seconds switch
    {
        60                          => $"1 {_strings[Text.Minute]}",
        > 60 when seconds % 60 == 0 => $"{seconds / 60} {_strings[Text.Minutes]}",
        _                           => $"{seconds} {_strings[Text.Seconds]}",
    };
#pragma warning restore IDE0055
}
