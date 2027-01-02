namespace WanderLock.Services;

/// <summary>
/// Logs each lock, return and unlock with what decided it: the signal, the limit it is compared with, and how long the
/// PC had been idle. Also why the PC stays open although a device is away, or locked although one is close.
/// </summary>
/// <param name="monitor">For the signal at the moment someone unlocks by hand.</param>
/// <param name="settings">The current settings, read for each line.</param>
public sealed class AutomationLog(ILog log, IIdleTimeSource idle, ProximityMonitor monitor, Func<Settings> settings,
    DeviceNumbers devices) : IAutomationReaction
{
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly IIdleTimeSource _idle = idle ?? throw new ArgumentNullException(nameof(idle));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly DeviceNumbers _devices = devices ?? throw new ArgumentNullException(nameof(devices));

    private int IdleSeconds => (int)_idle.GetIdleTime().TotalSeconds;

    public void AutomaticallyLocked(AwayAction locked)
    {
        var what = (locked.Outcome == AwayOutcome.DisplayOff, locked.IsSimulated) switch
        {
            (false, false) => "Locked",
            (true, false) => "Turned the display off",
            (false, true) => "Dry run, would have locked",
            (true, true) => "Dry run, would have turned the display off",
        };
        _log.Info($"{what}: {_devices.Of(locked.Device)} {Why(locked.Reason, locked.Rssi)}, PC idle for {IdleSeconds} s");
    }

    public void LockDelayed(DelayedAwayAction delayed)
    {
        var held = delayed.Outcome == AwayOutcome.DisplayOff ? "Display not turned off yet" : "Not locked yet";
        var what = delayed.Cause switch
        {
            LockDelay.Refused => "Windows refused to lock, trying again",
            LockDelay.Unfinished => "Windows accepted the lock, but the PC isn't locked, trying again",
            _ => FormattableString.Invariant($"{held}, the PC is in use (idle for {IdleSeconds} s)"),
        };
        _log.Info($"{what}: {_devices.Of(delayed.Device)} {Why(delayed.Reason, delayed.Rssi)}");
    }

    public void NotLocked(NoLockReason why, Guid? device)
    {
        var who = _devices.Of(device);
        _log.Info($"{why switch
        {
            NoLockReason.BothActionsOff => $"Not locked: {who} is away, but both actions under When Away are off",
            NoLockReason.AlreadyDone => $"Not locked again: {who} is away, but the app acted on this absence already, and someone signed in by hand",
            NoLockReason.SignalLossIgnored => $"Not locked: {who} is lost, but a lost signal is set to not lock",
            NoLockReason.SignalImproved => $"Not locked yet: {who} is no longer weak, but not close either; still checking",
            _ => $"Not locked: {who}, {why}",
        }}");
    }

    public void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay)
    {
        var display = (wokeDisplay, left.IsSimulated) switch
        {
            (false, _) => "",
            (true, false) => "; woke the display",
            (true, true) => "; dry run, would have woken the display",
        };
        _log.Info($"Back: {_devices.Of(update.Device)}, {Signal(update.Rssi, _settings().BackRssiThreshold)}{display}");
    }

    public void SessionLocked(bool byApp, bool userHadLeft) =>
        _log.Info($"Windows reports the PC locked, {(byApp ? "by the app" : $"not by the app: Win+L, Windows itself or another program; PC idle for {IdleSeconds} s, the user {(userHadLeft ? "counts as gone already" : "doesn't count as gone")}")}");

    public void SessionUnlocked() => _log.Info($"Windows reports the PC unlocked");

    public void UnlockRequested(UnlockRequest request) =>
        _log.Info($"{(request.IsSimulated ? "Dry run, would have unlocked" : "Asked the sign-in plug-in to unlock")}: {_devices.Of(request.Device)}, {Signal(request.Rssi, _settings().BackRssiThreshold)}");

    public void UnlockNotSent(UnlockAnswer why)
    {
        var reason = why.Result switch
        {
            UnlockRequestResult.NotListening => "the sign-in plug-in isn't listening",
            UnlockRequestResult.NotTrusted => "the pipe doesn't belong to Windows, so nothing was sent",
            UnlockRequestResult.AccessDenied => "Windows denied access to the sign-in plug-in",
            UnlockRequestResult.NoAnswer => "the sign-in plug-in didn't answer in time",
            UnlockRequestResult.NotLocked => "the sign-in plug-in says that the PC isn't locked",
            UnlockRequestResult.Refused => "the sign-in plug-in refused this user",
            _ => $"the connection to the sign-in plug-in failed{(why.Problem.Length > 0 ? $" ({why.Problem})" : "")}",
        };
        _log.Info($"Can't unlock: {reason}");
    }

    public void UnlockHeldBack(UnlockObstacle why)
    {
        var reason = why switch
        {
            UnlockObstacle.TurnedOff => "unlocking is turned off",
            UnlockObstacle.NewerSettings => "the settings are from a newer version of the app",
            UnlockObstacle.NotInstalled => "unlock support isn't installed",
            UnlockObstacle.NeedsUpdate => "the installed unlock support doesn't work with this version of the app (Update Unlock Support…)",
            UnlockObstacle.DisplayOff => "the display is off, and the app may not wake it",
            UnlockObstacle.NotLockedByTheApp => _settings().OtherLockUnlock switch
            {
                OtherLockUnlock.AwayAndBack => "the app didn't lock it, so the device must go away and come back first",
                OtherLockUnlock.ScreenWake => "the app didn't lock it, so the device must go away and come back first, or someone wake the screen",
                _ => "the app didn't lock it, and the settings leave such locks to the user",
            },
            UnlockObstacle.DeviceOnlyLocks => "it is followed by name, and such devices may only lock",
            UnlockObstacle.AnotherDeviceAway => "another device is away",
            UnlockObstacle.AnotherDeviceNotClose => "all devices have to be close, and another one isn't yet",
            UnlockObstacle.GaveUp => "the sign-in plug-in was asked several times, and the PC is still locked",
            _ => why.ToString(),
        };
        _log.Info($"Left locked although a device is close: {reason}");
    }

    public void LockedDisplayWoken(bool isSimulated) => _log.Info($"{(isSimulated
        ? "Dry run, would have woken the display: a device is close"
        : "Woke the display: a device is close and the PC is locked")}");

    public void DisplayLeftOn() =>
        _log.Info($"Left the display on: by the time the lock was confirmed, the user was back, or the PC had slept");

    public void Unlocked(UnlockRequest request) => _log.Info($"The app's request unlocked the PC");

    public void UnlockedManually()
    {
        var limit = _settings().BackRssiThreshold;
        var signals = _monitor.Readings.Select(r => $"{_devices.Of(r.Device)} {Signal(r.Rssi, limit)}");
        _log.Info($"Unlocked by hand; signal: {string.Join(", ", signals)}");
    }

    public void PasswordMissing() => _log.Info($"Can't unlock: no password is stored, or it can't be read");

    public void PasswordRejected(UnlockAnswer why)
    {
        if (why.Problem.Length == 0) // from a sign-in plug-in that doesn't say why
            _log.Info($"Can't unlock: Windows rejected the stored password");
        else
            _log.Info($"Can't unlock: the system refused the sign-in: {why.Problem}");
    }

    /// <summary>Why the PC locks: a lost signal by how long it waited, since the last signal may have been strong.</summary>
    private string Why(AwayReason reason, int? rssi) => reason == AwayReason.Lost
        ? FormattableString.Invariant($"lost, no signal for {_settings().SignalTimeout / 1000} s")
        : $"away, {Signal(rssi, _settings().AwayRssiThreshold)}";

    private static string Signal(int? rssi, int limit) => rssi is { } value
        ? FormattableString.Invariant($"{value} dBm (limit {limit} dBm)")
        : "no signal";
}
