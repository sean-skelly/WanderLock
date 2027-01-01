using System.Text.Json;

namespace WanderLock.Services;

/// <summary>
/// What files saved by earlier versions may still hold, and what replaced it: some options are gone, others only have
/// another name since 2026-12-28. Nothing here is saved again.
/// </summary>
internal sealed class RetiredSettings
{
    /// <summary>The value of the old "Turn Off the Display Only"; any other value locked.</summary>
    private const int BlankScreen = 1;

    /// <summary>The longest choice under Prevent Locking While PC Is in Use (ms); 2 and 5 minutes were choices too.</summary>
    private const int LongestInUseFor = 60_000;

    /// <summary>
    /// Other Locks "after a delay", which could unlock a PC with nobody there. Its number is not used again, so it can't turn
    /// into another choice.
    /// </summary>
    private const OtherLockUnlock UnlockAfterADelay = (OtherLockUnlock)2;

    /// <summary>Options that only have another name now.</summary>
    private static readonly (string Old, string New)[] Renamed =
    [
        ("UnlockRssiThreshold", nameof(Settings.BackRssiThreshold)),
        ("LockRssiThreshold", nameof(Settings.AwayRssiThreshold)),
        ("DelayToLock", nameof(Settings.AwayAfter)),
        ("PreventLockWhileActive", nameof(Settings.PreventLockWhileInUse)),
        ("UnlockDeviceLogic", nameof(Settings.BackDeviceRule)),
        ("LockDeviceLogic", nameof(Settings.AwayDeviceRule)),
        ("LockEnabled", nameof(Settings.LockWhenAway)),
        ("UnlockEnabled", nameof(Settings.UnlockWhenBack)),
        ("WakeOnProximity", nameof(Settings.WakeDisplayWhenBack)),
        ("MonitoringUuids", nameof(Settings.MonitoredDevices)),
    ];

    /// <summary>
    /// Options that don't count any more. Nothing ever filled <c>PairedDevices</c>. The first betas saved
    /// <c>AutoCheckUpdates</c> as on, although update checks were switched off and nobody could choose it. Automatic checks
    /// are off until the user turns them on, so they have a new name, <see cref="Settings.CheckForUpdatesAutomatically"/>.
    /// </summary>
    private static readonly string[] Forgotten = ["PairedDevices", "AutoCheckUpdates"];

    /// <summary>When Away: lock the PC, or only turn the display off.</summary>
    private int _unlockStrategy;

    /// <summary>Turn Off Screen on Lock.</summary>
    private bool _turnOffScreenOnLock;

    /// <summary>Use Screensaver to Lock: gone, such a PC is now locked.</summary>
    private bool _useScreensaverToLock;

    /// <summary>Wake without Unlocking: now Unlock the PC, unticked.</summary>
    private bool _wakeWithoutUnlocking;

    /// <summary>
    /// Take what is retired out of <paramref name="values"/>, and put what was renamed back under its new name. If both names
    /// are there, the new one counts: an older version can have added the old one again.
    /// </summary>
    public static RetiredSettings TakeFrom(OrderedDictionary<string, JsonElement> values)
    {
        // Before the renaming: with an old name, such as UnlockEnabled, these still count.
        var hasDisplayChoice = values.ContainsKey(nameof(Settings.TurnOffDisplayWhenAway));
        var hasUnlockChoice = values.ContainsKey(nameof(Settings.UnlockWhenBack));
        foreach (var (old, today) in Renamed)
        {
            if (values.Remove(old, out var value))
                values.TryAdd(today, value);
        }
        foreach (var name in Forgotten)
            values.Remove(name);
        var unlockStrategy = Take(values, "UnlockStrategy", notUnderstood: 0);
        var turnOffScreenOnLock = Take(values, "TurnOffScreenOnLock", notUnderstood: false);
        var useScreensaverToLock = Take(values, "UseScreensaverToLock", notUnderstood: false);
        var wakeWithoutUnlocking = Take(values, "WakeWithoutUnlocking", notUnderstood: true); // unlocks least
        return new RetiredSettings
        {
            _unlockStrategy = hasDisplayChoice ? 0 : unlockStrategy,
            _turnOffScreenOnLock = !hasDisplayChoice && turnOffScreenOnLock,
            _useScreensaverToLock = useScreensaverToLock,
            _wakeWithoutUnlocking = !hasUnlockChoice && wakeWithoutUnlocking,
        };
    }

    /// <summary>Set the options that replaced these, so that the app goes on doing the same.</summary>
    public void ApplyTo(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.LockWhenAway && _unlockStrategy == BlankScreen)
        {
            settings.LockWhenAway = false;
            settings.TurnOffDisplayWhenAway = true;
            settings.WakeDisplayWhenBack |= settings.UnlockWhenBack; // the return turned the display on again
        }
        else if (settings.LockWhenAway && _turnOffScreenOnLock && !_useScreensaverToLock) // the screensaver ruled it out
        {
            settings.TurnOffDisplayWhenAway = true;
        }

        if (_wakeWithoutUnlocking)
            settings.UnlockWhenBack = false;

        settings.InUseFor = Math.Min(settings.InUseFor, LongestInUseFor);
        if (settings.OtherLockUnlock == UnlockAfterADelay)
            settings.OtherLockUnlock = OtherLockUnlock.AwayAndBack;
    }

    private static T Take<T>(OrderedDictionary<string, JsonElement> values, string name, T notUnderstood) where T : struct
    {
        if (!values.Remove(name, out var value))
            return default;
        return SavedSettings.TryRead<T>(value, out var read) ? read : notUnderstood;
    }
}
