namespace BLEUnlock.ViewModel;

/// <summary>
/// What automation last did, for the tray menu: when and why it last locked, and the latest action since
/// (a return, or "Would unlock the PC" in a dry run).
/// </summary>
public sealed class AutomationViewModel : IAutomationReaction
{
    private readonly IDeviceDirectory _devices;
    private readonly IStrings _strings;
    private bool _onlyDisplayOff; // the last automatic lock only turned the display off
    private readonly Func<DateTime> _clock;
    private (DateTime At, string What, string Why)? _lastLock;

    /// <param name="clock">Local wall-clock time, for the last lock's time (default <see cref="DateTime.Now"/>).</param>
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

    /// <summary>Whether the latest action is the lock <see cref="LastLockText"/> already describes.</summary>
    public bool LastActionIsLock { get; private set; }

    /// <summary>
    /// When and why the PC was last locked (or the screensaver started, or the display turned off), kept after the user returns, so an
    /// unexpected lock can be explained afterwards. Empty until the first automatic lock.
    /// </summary>
    public string LastLockText { get; private set; } = "";

    /// <summary>Bring the last lock's time up to date (it gains the date once the lock is from an earlier day).</summary>
    public void Refresh()
    {
        if (_lastLock is { } last)
        {
            // The time alone while it is today, with the date once it isn't.
            var at = last.At.Date == _clock().Date ? last.At.ToString("t") : last.At.ToString("g");
            LastLockText = $"{last.What}: {at}, {last.Why}";
        }
    }

    public void UnlockRequested(UnlockRequest request) =>
        SetAction(request.IsSimulated
            ? _strings.Format(Text.ActionWouldUnlock, DeviceName(request.Device))
            : _strings.Format(Text.ActionUnlockRequested, DeviceName(request.Device)));

    public void AutomaticallyLocked(AutomaticLock locked)
    {
        _onlyDisplayOff = locked.Outcome == LockOutcome.DisplayOff;
#pragma warning disable IDE0055 // aligned by hand
        var action = (locked.Outcome, IsDryRun) switch
        {
            (LockOutcome.DisplayOff,         true)  => _strings[Text.ActionWouldTurnOffDisplay],
            (LockOutcome.DisplayOff,         false) => _strings[Text.ActionTurnedOffDisplay],
            (LockOutcome.ScreensaverStarted, true)  => _strings[Text.ActionWouldStartScreensaver],
            (LockOutcome.ScreensaverStarted, false) => _strings[Text.ActionStartedScreensaver],
            (_,                              true)  => _strings[Text.ActionWouldLock],
            (_,                              false) => _strings[Text.ActionLocked],
        };
        var what = locked.Outcome switch
        {
            LockOutcome.DisplayOff         => _strings[Text.DisplayLastTurnedOff],
            LockOutcome.ScreensaverStarted => _strings[Text.ScreensaverLastStarted],
            _                              => _strings[Text.LastLock],
        };
#pragma warning restore IDE0055
        var rssi = locked.Rssi is { } value ? $", {value} dBm" : "";
        SetAction($"{action} ({ReasonText(locked.Reason)}: {DeviceName(locked.Device)}{rssi})", isLock: true);

        var dryRun = IsDryRun ? $" ({_strings[Text.DryRunTag]})" : "";
        // The time is added in Refresh, which also adds the date once the lock is from an earlier day.
        _lastLock = (_clock(), $"{what}{dryRun}", $"{ReasonText(locked.Reason)} ({DeviceName(locked.Device)}{rssi})");
        Refresh();
    }

    public void UserReturned(PresenceUpdate update)
    {
        var device = DeviceName(update.Device);
        SetAction(_onlyDisplayOff
            ? (IsDryRun ? _strings.Format(Text.WouldWakeDisplay, device) : _strings.Format(Text.WokeDisplay, device))
            : _strings.Format(Text.Returned, device));
        _onlyDisplayOff = false;
    }

    private void SetAction(string text, bool isLock = false)
    {
        LastActionIsLock = isLock;
        LastActionText = text;
    }

    private string ReasonText(ProximityLockReason reason) =>
        reason == ProximityLockReason.Away ? _strings[Text.ReasonAway] : _strings[Text.ReasonLost];

    // The name Bluetooth has heard for the device this session.
    private string DeviceName(Guid? id) =>
        id is { } uuid ? _devices.GetDeviceName(uuid) ?? _strings[Text.UnknownDevice] : _strings[Text.UnknownDevice];
}
