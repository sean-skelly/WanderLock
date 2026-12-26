namespace BLEUnlock.Proximity;

/// <summary>
/// An automatic lock (or screensaver, or screen blank) that the engine performed.
/// </summary>
/// <param name="Reason">Why; never <see cref="ProximityLockReason.None"/>.</param>
/// <param name="Outcome">What came of it (in a dry run: would have); never <see cref="LockOutcome.None"/>.</param>
public sealed record AutomaticLock(ProximityLockReason Reason, LockOutcome Outcome, Guid? Device, int? Rssi,
    bool IsSimulated = false)
{
    public ProximityLockReason Reason { get; } = Reason != ProximityLockReason.None
        ? Reason
        : throw new ArgumentOutOfRangeException(nameof(Reason), "A lock needs a reason");

    public LockOutcome Outcome { get; } = Outcome != LockOutcome.None
        ? Outcome
        : throw new ArgumentOutOfRangeException(nameof(Outcome), "Nothing was locked");
}

/// <summary>
/// Acts on <see cref="ProximityMonitor"/> presence changes: locks the PC (or blanks the screen) when the
/// user walks away, and undoes a screen blank when they return. Ported from the macOS AppDelegate
/// (updatePresence, startAutomaticLockChecks, evaluateAutomaticLock), with the Windows unlock strategy
/// from PLAN §4 Risk 1.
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

    private readonly ProximityMonitor _monitor;
    private readonly IIdleTimeSource _idle;
    private readonly IWorkstation _workstation;
    private readonly IAutomationReaction _reactions;
    private readonly IDisposable _monitorListening;
    private readonly SingleListener<(Action<PresenceUpdate> PresenceUpdated, Action<AutomaticLock> AutomaticallyLocked)> _next = new();
    private UnlockStrategy _strategy;
    private bool _preventLockWhileActive;
    private bool _lockEnabled;
    private bool _unlockEnabled;
    private bool _lockChecksActive;
    private Guid? _pendingLockDevice;
    private int? _pendingLockRssi;
    private TimeSpan? _lockResumesAt; // locking was turned on while the lock rule held: start the lock checks then
    private (Guid? Device, int? Rssi) _lastAway; // from the latest update that made the lock rule hold, locking on or off
    private LockOutcome _lastOutcome; // of the lock the user hasn't returned from yet; None without one
    private Settings _lockOptions = new();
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
        ApplySettings(settings);
        _monitorListening = _monitor.Listen(OnPresenceUpdated);
    }

    /// <summary>
    /// Pass each presence update on to the next step of the decision path (the unlocker) once the engine has acted on
    /// it, and each lock or screen blank as it happens, until the returned handle is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    public IDisposable Listen(Action<PresenceUpdate> presenceUpdated, Action<AutomaticLock> automaticallyLocked)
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
        var wasEnabled = _lockEnabled;
        _monitor.Configure(settings);
        ApplySettings(settings);
        if (_lockEnabled && !wasEnabled)
            _lockResumesAt = _monitor.Now + LockResumeDelay;
    }

    /// <summary>
    /// Fire due monitor deadlines and re-evaluate a pending lock. Call about once a second.
    /// </summary>
    public void Tick()
    {
        _monitor.Tick();
        ResumeLockChecksIfDue();
        if (_lockChecksActive)
            EvaluateAutomaticLock();
    }

    private void ResumeLockChecksIfDue()
    {
        if (_lockResumesAt is not { } at || _monitor.Now < at)
            return;
        _lockResumesAt = null;
        if (!_monitor.ShouldLock || _lockChecksActive)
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

    /// <summary>Resume after <see cref="Suspend"/>.</summary>
    public void Resume() => _monitor.Resume();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _monitorListening.Dispose();
    }

    private void ApplySettings(Settings settings)
    {
        settings.Validate();
        _strategy = settings.UnlockStrategy;
        _preventLockWhileActive = settings.PreventLockWhileActive;
        _lockEnabled = settings.LockEnabled;
        _unlockEnabled = settings.UnlockEnabled;
        _lockOptions = settings.Clone(); // a snapshot: later edits to the caller's object don't leak in
        if (!_lockEnabled)
            CancelLockChecks();
    }

    private void OnPresenceUpdated(PresenceUpdate update)
    {
        ActOn(update);
        _next.Current.PresenceUpdated?.Invoke(update);
    }

    private void ActOn(PresenceUpdate update)
    {
        // Lock takes precedence when both rules hold (needed for "any away" with several devices).
        if (update.ShouldLock)
        {
            // A device seen close again while the rule still holds isn't the one that left.
            if (!update.FreshCloseEvidenceOnly)
                _lastAway = (update.Device, update.Rssi);
            if (!_lockEnabled)
                return;
            (_pendingLockDevice, _pendingLockRssi) = _lastAway;
            if (!_lockChecksActive)
            {
                _lockChecksActive = true;
                EvaluateAutomaticLock();
            }
        }
        else if (update.ShouldUnlock)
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
        if (!_monitor.ShouldLock || _workstation.IsLocked)
        {
            CancelLockChecks();
            return;
        }

        var reason = _monitor.AutomaticLockReason(_idle.GetIdleTime(), _preventLockWhileActive);
        if (reason != ProximityLockReason.None)
        {
            Act(reason);
            return;
        }

        // Keep checking while an away delay is still running, or while activity protection is only
        // deferring an already-confirmed lock. Otherwise stop: nothing will change until the next update.
        var hasPotentialReason = _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false) != ProximityLockReason.None;
        if (!hasPotentialReason && !_monitor.HasFreshWeakEvidence())
            CancelLockChecks();
    }

    /// <summary>
    /// Lock, and report it if it worked. If not, the lock checks go on, so the next tick tries again.
    /// </summary>
    private void Act(ProximityLockReason reason)
    {
        var outcome = LockOutcome.DisplayOff;
        if (_strategy.LocksSession())
            outcome = _workstation.LockAsConfigured(_lockOptions);
        else
            _workstation.TurnOffDisplay();
        if (outcome == LockOutcome.None)
            return;

        var locked = new AutomaticLock(reason, outcome, _pendingLockDevice, _pendingLockRssi, _workstation.IsSimulated);
        CancelLockChecks();
        _lastOutcome = outcome;
        _next.Current.AutomaticallyLocked?.Invoke(locked);
        _reactions.AutomaticallyLocked(locked);
    }

    private void OnUserReturned(PresenceUpdate update)
    {
        if (_lastOutcome == LockOutcome.None)
            return;

        var onlyDisplayOff = _lastOutcome == LockOutcome.DisplayOff;
        _lastOutcome = LockOutcome.None;
        if (onlyDisplayOff && _unlockEnabled)
            _workstation.WakeDisplay();
        _reactions.UserReturned(update);
    }

    private void CancelLockChecks()
    {
        _lockResumesAt = null;
        _lockChecksActive = false;
        _pendingLockDevice = null;
        _pendingLockRssi = null;
    }
}
