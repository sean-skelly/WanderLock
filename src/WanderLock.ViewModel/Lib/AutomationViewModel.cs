namespace WanderLock.ViewModel;

/// <summary>
/// What automation last did, for the tray menu: when and why it last locked, when it last unlocked, and the
/// latest action if it was neither (a return, for example).
/// </summary>
public sealed class AutomationViewModel : IAutomationReaction
{
    private readonly IDeviceDirectory _devices;
    private readonly IStrings _strings;
    private readonly Func<DateTime> _clock;
    private (DateTime At, string What, string Why)? _lastLock;
    private (DateTime At, string What, string Why)? _lockBefore; // in case the last one comes to nothing
    private (DateTime At, string What, string For)? _lastUnlock;

    /// <param name="clock">Local wall-clock time, for the times of the last lock and unlock (default <see cref="DateTime.Now"/>).</param>
    public AutomationViewModel(IWorkstation workstation, IDeviceDirectory devices, IStrings strings, Func<DateTime>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(workstation);
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        _clock = clock ?? (() => DateTime.Now);

        IsDryRun = workstation.IsSimulated;
        Refresh();
    }

    /// <summary>True while locking is simulated: actions are reported, not performed.</summary>
    public bool IsDryRun { get; }

    /// <summary>The latest thing automation did (or in a dry run would have done); empty until then.</summary>
    public string LastActionText { get; private set; } = "";

    /// <summary>
    /// Whether <see cref="LastLockText"/> or <see cref="LastUnlockText"/> already describes the latest action.
    /// </summary>
    public bool LastActionHasItsOwnLine { get; private set; }

    /// <summary>
    /// When and why the PC was last locked (or the display turned off), kept after the user returns, so an unexpected
    /// lock can be explained afterwards. Empty until the first automatic lock.
    /// </summary>
    public string LastLockText { get; private set; } = "";

    /// <summary>
    /// When the app last unlocked the PC, and for which device (in a dry run: when it would have). Not for an unlock by
    /// hand. Empty until then.
    /// </summary>
    public string LastUnlockText { get; private set; } = "";

    /// <summary>Bring the times up to date (they gain the date once they are from an earlier day).</summary>
    public void Refresh()
    {
        LastLockText = _lastLock is { } locked ? $"{locked.What}: {TimeOf(locked.At)}, {locked.Why}" : "";
        if (_lastUnlock is { } unlocked)
            LastUnlockText = $"{unlocked.What}: {TimeOf(unlocked.At)} ({unlocked.For})";
    }

    /// <summary>The time alone while it is today, with the date once it isn't.</summary>
    private string TimeOf(DateTime at) => at.ToString(at.Date == _clock().Date ? "t" : "g");

    public void UnlockRequested(UnlockRequest request)
    {
        if (request.IsSimulated)
        {
            SetAction(_strings.Format(Text.ActionWouldUnlock, DeviceName(request.Device)), hasItsOwnLine: true);
            SetLastUnlock(request); // nothing more will come of it
        }
        else
            SetAction(_strings.Format(Text.ActionUnlockRequested, DeviceName(request.Device)));
    }

    public void Unlocked(UnlockRequest request)
    {
        LastActionHasItsOwnLine = true;
        SetLastUnlock(request);
    }

    private void SetLastUnlock(UnlockRequest request)
    {
        _lastUnlock = (_clock(), $"{_strings[Text.LastUnlock]}{DryRunSuffix}", $"{DeviceName(request.Device)}{SignalSuffix(request.Rssi)}");
        Refresh();
    }

    private string DryRunSuffix => IsDryRun ? $" ({_strings[Text.DryRunTag]})" : "";

    private static string SignalSuffix(int? rssi) => rssi is { } value ? $", {value} dBm" : "";

    public void AutomaticallyLocked(AwayAction locked)
    {
#pragma warning disable IDE0055 // aligned by hand
        var action = (locked.Outcome, IsDryRun) switch
        {
            (AwayOutcome.DisplayOff, true)  => _strings[Text.ActionWouldTurnOffDisplay],
            (AwayOutcome.DisplayOff, false) => _strings[Text.ActionTurnedOffDisplay],
            (_,                      true)  => _strings[Text.ActionWouldLock],
            (_,                      false) => _strings[Text.ActionLocked],
        };
        var what = locked.Outcome switch
        {
            AwayOutcome.DisplayOff => _strings[Text.DisplayLastTurnedOff],
            _                      => _strings[Text.LastLock],
        };
#pragma warning restore IDE0055
        // A lost device has only an old signal, which says nothing about the lock.
        var rssi = locked.Reason == AwayReason.Lost ? "" : SignalSuffix(locked.Rssi);
        SetAction($"{action} ({ReasonText(locked.Reason)}: {DeviceName(locked.Device)}{rssi})", hasItsOwnLine: true);

        // The time is added in Refresh, which also adds the date once the lock is from an earlier day.
        _lockBefore = _lastLock;
        _lastLock = (_clock(), $"{what}{DryRunSuffix}", $"{ReasonText(locked.Reason)} ({DeviceName(locked.Device)}{rssi})");
        Refresh();
    }

    /// <summary>Take back a lock that came to nothing; it is reported again once the PC is locked.</summary>
    public void LockDelayed(DelayedAwayAction delayed)
    {
        if (delayed.Cause != LockDelay.Unfinished)
            return;
        _lastLock = _lockBefore;
        SetAction("");
        Refresh();
    }

    public void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay)
    {
        var device = DeviceName(update.Device);
        SetAction(wokeDisplay
            ? (IsDryRun ? _strings.Format(Text.WouldWakeDisplay, device) : _strings.Format(Text.WokeDisplay, device))
            : _strings.Format(Text.Returned, device));
    }

    private void SetAction(string text, bool hasItsOwnLine = false)
    {
        LastActionHasItsOwnLine = hasItsOwnLine;
        LastActionText = text;
    }

    private string ReasonText(AwayReason reason) =>
        reason == AwayReason.Away ? _strings[Text.ReasonAway] : _strings[Text.ReasonLost];

    // The name Bluetooth has heard for the device this session.
    private string DeviceName(Guid? id) =>
        id is { } uuid ? _devices.GetDeviceName(uuid) ?? _strings[Text.UnknownDevice] : _strings[Text.UnknownDevice];
}
