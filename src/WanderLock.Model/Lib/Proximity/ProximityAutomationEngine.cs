namespace WanderLock.Proximity;

/// <summary>
/// An automatic lock (or only the display turned off) that the engine performed.
/// </summary>
/// <param name="Reason">Why; never <see cref="AwayReason.None"/>.</param>
/// <param name="Outcome">What came of it (in a dry run: would have); never <see cref="AwayOutcome.None"/>.</param>
/// <param name="IsRepeat">The user left once, but this lock was reported before: Windows didn't finish the first one
/// (<see cref="LockDelay.Unfinished"/>).</param>
public sealed record AwayAction(AwayReason Reason, AwayOutcome Outcome, Guid? Device, int? Rssi,
    bool IsSimulated = false, bool IsRepeat = false)
{
    public AwayReason Reason { get; } = Reason != AwayReason.None
        ? Reason
        : throw new ArgumentOutOfRangeException(nameof(Reason), "A lock needs a reason");

    public AwayOutcome Outcome { get; } = Outcome != AwayOutcome.None
        ? Outcome
        : throw new ArgumentOutOfRangeException(nameof(Outcome), "Nothing was locked");
}

/// <summary>Why a lock that is due hasn't happened yet.</summary>
public enum LockDelay
{
    /// <summary>It hasn't been held up.</summary>
    None,
    /// <summary>Prevent Locking While PC Is in Use: the keyboard or mouse was used too recently.</summary>
    PcInUse,
    /// <summary>Windows refused the lock; each tick tries again.</summary>
    Refused,
    /// <summary>
    /// Windows accepted the lock, and it was reported, but the PC didn't lock. The engine tries again, and reports the
    /// lock once more when the PC really is locked (<see cref="AwayAction.IsRepeat"/>).
    /// </summary>
    Unfinished,
}

/// <summary>A lock that is due but held up.</summary>
/// <param name="Cause">What holds it up; never <see cref="LockDelay.None"/>.</param>
/// <param name="Reason">Why it is due.</param>
/// <param name="Outcome">What would come of it: a lock, or only the display turned off.</param>
/// <param name="Device">The device that went away, with its RSSI then.</param>
public sealed record DelayedAwayAction(LockDelay Cause, AwayReason Reason, AwayOutcome Outcome, Guid? Device, int? Rssi);

/// <summary>
/// Acts on <see cref="ProximityMonitor"/> presence changes: locks the PC, turns the display off, or both when the
/// user walks away, and on their return wakes the display of a PC it did not lock. Ported from the macOS AppDelegate
/// (updatePresence, startAutomaticLockChecks, evaluateAutomaticLock).
/// </summary>
/// <remarks>
/// The owner calls <see cref="Tick"/> about once a second. Each tick fires the monitor's deadlines and,
/// while a lock is pending, re-evaluates it, as the macOS 1 Hz lock-check timer does. Not thread-safe:
/// call every member, and deliver monitor samples, on one thread.
/// <para>
/// The decision path runs in a written order: the monitor reports each presence update to the engine, the engine acts
/// on it, then passes it on to its one listener (<see cref="Listen"/>, the unlocker). A lock reaches that listener as
/// it happens, so before the update that caused it, and then the parts that react to it (<see cref="IAutomationReaction"/>).
/// </para>
/// </remarks>
public sealed class ProximityAutomationEngine : IDisposable
{
    /// <summary>
    /// Turning locking on while the lock rule already holds (the device went while it was off) locks this much later,
    /// not while the user is still clicking the menu.
    /// </summary>
    public static readonly TimeSpan LockResumeDelay = TimeSpan.FromSeconds(1);

    /// <summary>A signal that is between weak and close for less than this is only on its way back.</summary>
    private static readonly TimeSpan SignalImprovedFor = TimeSpan.FromSeconds(10);

    private readonly ProximityMonitor _monitor;
    private readonly IIdleTimeSource _idle;
    private readonly IWorkstation _workstation;
    private readonly IAutomationReaction _reactions;
    private readonly IDisposable _monitorListening;
    private readonly SingleListener<(Action<PresenceUpdate> PresenceUpdated, Action<AwayAction> AutomaticallyLocked)> _next = new();
    private Settings _settings;
    private bool _lockChecksActive;
    private LockDelay _reportedDelay; // of the pending lock, so that it is reported once and not on every tick
    private readonly HashSet<NoLockReason> _reportedNoLock = []; // for this absence, for the same reason
    private TimeSpan? _noReasonSince; // the lock checks found no reason to lock from then on
    private Guid? _pendingLockDevice;
    private int? _pendingLockRssi;
    private TimeSpan? _lockResumesAt; // locking was turned on while the lock rule held: start the lock checks then
    private (Guid? Device, int? Rssi) _lastAway; // from the latest update that made the lock rule hold, locking on or off
    private AwayAction? _returnsFrom; // the lock the user hasn't returned from yet
    private AwayOutcome _doneForAbsence; // what was done since the user left; kept through a sleep, until a device is close
    private AwayAction? _unconfirmedLock; // Windows accepted it, but hasn't said yet that the PC is locked
    private bool _isRepeating; // the lock reported last came to nothing, and the next one replaces it
    private bool _disposed;

    /// <param name="reactions">Told about each lock and return, after the unlocker.</param>
    public ProximityAutomationEngine(ProximityMonitor monitor, IIdleTimeSource idle, IWorkstation workstation, Settings settings,
        IAutomationReaction reactions)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        ArgumentNullException.ThrowIfNull(settings);
        _reactions = reactions ?? throw new ArgumentNullException(nameof(reactions));
        _settings = settings.ValidCopy();
        _monitorListening = _monitor.Listen(OnPresenceUpdated);
    }

    /// <summary>
    /// Pass each presence update on to the next step of the decision path (the unlocker) once the engine has acted on
    /// it, and each lock (or display turned off) as it happens, until the returned handle is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    public IDisposable Listen(Action<PresenceUpdate> presenceUpdated, Action<AwayAction> automaticallyLocked)
    {
        ArgumentNullException.ThrowIfNull(presenceUpdated);
        ArgumentNullException.ThrowIfNull(automaticallyLocked);
        return _next.Listen((presenceUpdated, automaticallyLocked));
    }

    /// <summary>
    /// Apply new settings to the engine and its monitor. Turning locking on while the lock rule already holds starts
    /// the lock checks <see cref="LockResumeDelay"/> later, on a <see cref="Tick"/>, if the rule still holds then.
    /// </summary>
    public void Configure(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var before = _settings;
        _monitor.Configure(settings);
        _settings = settings.ValidCopy();
        if (!_settings.ActsWhenAway)
            CancelLockChecks();
        else if (!before.ActsWhenAway || (_settings.LockWhenAway && !before.LockWhenAway))
            _lockResumesAt = _monitor.Now + LockResumeDelay;
    }

    /// <summary>
    /// Fire due monitor deadlines and re-evaluate a pending lock. Call about once a second.
    /// </summary>
    public void Tick()
    {
        _monitor.Tick();
        NoticeEndOfAbsence();
        CheckLastLock();
        ResumeLockChecksIfDue();
        if (_lockChecksActive)
            EvaluateAutomaticLock();
    }

    /// <summary>
    /// Windows only starts a lock. Once the PC is locked, turn the display off if that is ticked. If the lock came to nothing,
    /// start the lock checks again: nothing else would, since the device stays away.
    /// </summary>
    private void CheckLastLock()
    {
        if (_unconfirmedLock is not { } last)
            return;
        var progress = _workstation.CheckLock();
        if (progress == LockProgress.Started)
            return;
        _unconfirmedLock = null;

        if (progress != LockProgress.Failed)
        {
            // Only now: with the display off, a PC that stayed open would look locked. Left on for a user who is back already.
            if (_settings.TurnOffDisplayWhenAway)
            {
                if (_monitor.IsAway && (progress == LockProgress.None || _workstation.IsLocked))
                    _workstation.TurnOffDisplay();
                else
                    _reactions.DisplayLeftOn();
            }
            if (!_isRepeating)
                return;
            _isRepeating = false;
            _reactions.AutomaticallyLocked(last with { IsRepeat = true });
            return;
        }

        _doneForAbsence = AwayOutcome.None;
        if (_monitor.IsAway && _settings.LockWhenAway)
        {
            (_pendingLockDevice, _pendingLockRssi) = (last.Device, last.Rssi);
            _lockChecksActive = true;
            if (!_isRepeating)
                ReportDelay(LockDelay.Unfinished, last.Reason);
            _isRepeating = true;
        }
    }

    private void ResumeLockChecksIfDue()
    {
        if (_lockResumesAt is not { } at || _monitor.Now < at)
            return;
        _lockResumesAt = null;
        if (!_monitor.IsAway || _lockChecksActive)
            return;
        (_pendingLockDevice, _pendingLockRssi) = _lastAway;
        _lockChecksActive = true;
    }

    /// <summary>
    /// Suspend for system sleep or Bluetooth off: cancel any pending lock and suspend the monitor.
    /// </summary>
    public void Suspend()
    {
        CancelLockChecks();
        _monitor.Suspend();
    }

    /// <summary>
    /// Resume after <see cref="Suspend"/>. A device that is weak or lost from now on locks the PC, unless that was done
    /// before the suspension and the user hasn't been back since.
    /// </summary>
    public void Resume() => _monitor.Resume();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _monitorListening.Dispose();
    }

    private void OnPresenceUpdated(PresenceUpdate update)
    {
        ActOn(update);
        _next.Current.PresenceUpdated?.Invoke(update);
    }

    /// <summary>
    /// What was done while the user was away counts until the lock rule surely isn't met. Checked on each tick too, because
    /// a device that is close doesn't always change what the rules say, and then there is no update.
    /// </summary>
    private void NoticeEndOfAbsence()
    {
        if (_monitor.IsKnownNotAway)
            _doneForAbsence = AwayOutcome.None;
    }

    /// <summary>
    /// The user has been away since before a suspension, and the app locked the PC for that already. Whoever uses it now
    /// signed in by hand, without the device. If only the display was turned off, a lock that is wanted by now is still due.
    /// </summary>
    private bool IsAlreadyDone =>
        !_monitor.SawDeparture && (_doneForAbsence == AwayOutcome.SessionLocked || _doneForAbsence == IntendedOutcome);

    private void ActOn(PresenceUpdate update)
    {
        NoticeEndOfAbsence();
        // Lock takes precedence when both rules hold (needed for "any away" with several devices).
        if (update.IsAway)
        {
            // With "any away", one device can be seen close while another is still away. It isn't the one that left, so it
            // starts no lock: after a lock and a sign-in by hand, that would be a second one for the same absence.
            if (update.DeviceIsClose)
                return;
            _lastAway = (update.Device, update.Rssi);
            if (!_settings.ActsWhenAway || IsAlreadyDone)
            {
                ReportNotLocked(_settings.ActsWhenAway ? NoLockReason.AlreadyDone : NoLockReason.BothActionsOff, update.Device);
                return;
            }
            (_pendingLockDevice, _pendingLockRssi) = _lastAway;
            if (!_lockChecksActive)
            {
                _lockChecksActive = true;
                EvaluateAutomaticLock();
            }
        }
        else if (update.IsBack)
        {
            CancelLockChecks();
            if (_monitor.HasStableUnlockEvidence())
                OnUserReturned(update);
        }
        else
        {
            CancelLockChecks();
        }
    }

    private void EvaluateAutomaticLock()
    {
        if (!_monitor.IsAway || _workstation.IsLocked)
        {
            CancelLockChecks();
            return;
        }

        var idle = _idle.GetIdleTime();
        var reason = _monitor.AutomaticLockReason(idle, _settings.PreventLockWhileInUse);
        if (reason != AwayReason.None || _monitor.WouldLockOnSignalLoss)
            _noReasonSince = null;
        if (reason != AwayReason.None)
            Act(reason);
        else if (_monitor.AutomaticLockReason(idle, protectWhileActive: false) is var held and not AwayReason.None)
            ReportDelay(LockDelay.PcInUse, held);
        else if (_monitor.WouldLockOnSignalLoss)
            ReportNotLocked(NoLockReason.SignalLossIgnored, _pendingLockDevice);
        else if (_monitor.Now - (_noReasonSince ??= _monitor.Now) >= SignalImprovedFor)
            ReportNotLocked(NoLockReason.SignalImproved, _pendingLockDevice);
        // Otherwise keep checking while the lock rule holds. A device that counts as away stays so until it is close
        // again, so if its signal only gets a little better while the PC is in use, no update would start the checks again.
    }

    /// <summary>
    /// Lock, and report it if it worked. If not, the lock checks go on, so the next tick tries again. The reactions
    /// don't hear of a repeated lock until it is confirmed (<see cref="CheckLastLock"/>): they were told once already.
    /// </summary>
    private void Act(AwayReason reason)
    {
        var outcome = StartLockOrTurnOffDisplay();
        if (outcome == AwayOutcome.None)
        {
            ReportDelay(LockDelay.Refused, reason);
            return;
        }

        var locked = new AwayAction(reason, outcome, _pendingLockDevice, _pendingLockRssi, _workstation.IsSimulated);
        var isRepeat = _isRepeating && outcome == AwayOutcome.SessionLocked;
        CancelLockChecks();
        _isRepeating = isRepeat;
        _returnsFrom = locked;
        _doneForAbsence = outcome;
        _unconfirmedLock = outcome == AwayOutcome.SessionLocked ? locked : null;
        _next.Current.AutomaticallyLocked?.Invoke(locked);
        if (!isRepeat)
            _reactions.AutomaticallyLocked(locked);
    }

    private void ReportDelay(LockDelay cause, AwayReason reason)
    {
        if (_reportedDelay == cause)
            return;
        _reportedDelay = cause;
        _reactions.LockDelayed(new DelayedAwayAction(cause, reason, IntendedOutcome, _pendingLockDevice, _pendingLockRssi));
    }

    /// <summary>A PC that is locked already needs no reason.</summary>
    private void ReportNotLocked(NoLockReason why, Guid? device)
    {
        if (!_workstation.IsLocked && _reportedNoLock.Add(why))
            _reactions.NotLocked(why, device);
    }

    /// <summary>
    /// Do what is ticked under When Away. With a lock, the display waits until the PC is locked (<see cref="CheckLastLock"/>).
    /// </summary>
    /// <returns>What came of it; <see cref="AwayOutcome.None"/> if Windows refused the lock.</returns>
    private AwayOutcome StartLockOrTurnOffDisplay()
    {
        if (_settings.LockWhenAway)
            return _workstation.Lock() ? AwayOutcome.SessionLocked : AwayOutcome.None;
        _workstation.TurnOffDisplay();
        return AwayOutcome.DisplayOff;
    }

    /// <summary>What walking away comes to with these settings, unless Windows refuses.</summary>
    private AwayOutcome IntendedOutcome => _settings.LockWhenAway ? AwayOutcome.SessionLocked : AwayOutcome.DisplayOff;

    private void OnUserReturned(PresenceUpdate update)
    {
        if (_returnsFrom is not { } left)
            return;

        _returnsFrom = null;
        var wakes = left.Outcome == AwayOutcome.DisplayOff && _settings.WakeDisplayWhenBack;
        if (wakes)
            _workstation.WakeDisplay();
        _reactions.UserReturned(update, left, wakes);
    }

    private void CancelLockChecks()
    {
        _lockResumesAt = null;
        _lockChecksActive = false;
        _reportedDelay = LockDelay.None;
        _reportedNoLock.Clear();
        _noReasonSince = null;
        _isRepeating = false;
        _pendingLockDevice = null;
        _pendingLockRssi = null;
    }
}
