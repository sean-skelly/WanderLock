namespace BLEUnlock.Proximity;

/// <summary>
/// An automatic lock (or screen blank) that the engine performed.
/// </summary>
/// <param name="Reason">Why; never <see cref="ProximityLockReason.None"/>.</param>
public sealed record AutomaticLock(ProximityLockReason Reason, UnlockStrategy Strategy, Guid? Device, int? Rssi,
    bool IsSimulated = false)
{
    public ProximityLockReason Reason { get; } = Reason != ProximityLockReason.None
        ? Reason
        : throw new ArgumentOutOfRangeException(nameof(Reason), "A lock needs a reason");

    /// <summary>Whether the session was locked, rather than only the display turned off.</summary>
    public bool LockedSession => Strategy.LocksSession();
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
    private UnlockStrategy? _actedWith;
    private Settings _lockOptions = new();
    private bool _disposed;

    /// <param name="reactions">Told about each lock and return, after the unlocker; nothing by default.</param>
    public ProximityAutomationEngine(ProximityMonitor monitor, IIdleTimeSource idle, IWorkstation workstation, Settings settings,
        IAutomationReaction? reactions = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        ArgumentNullException.ThrowIfNull(settings);
        _reactions = reactions ?? AutomationReactions.None;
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
    /// Apply new settings to the engine and its monitor.
    /// </summary>
    public void Configure(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _monitor.Configure(settings);
        ApplySettings(settings);
    }

    /// <summary>
    /// Fire due monitor deadlines and re-evaluate a pending lock. Call about once a second.
    /// </summary>
    public void Tick()
    {
        _monitor.Tick();
        if (_lockChecksActive)
            EvaluateAutomaticLock();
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
            if (!_lockEnabled)
                return;
            _pendingLockDevice = update.Device;
            _pendingLockRssi = update.Rssi;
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
            var device = _pendingLockDevice;
            var rssi = _pendingLockRssi;
            CancelLockChecks();
            Act(reason, device, rssi);
            return;
        }

        // Keep checking while an away delay is still running, or while activity protection is only
        // deferring an already-confirmed lock. Otherwise stop: nothing will change until the next update.
        var hasPotentialReason = _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false) != ProximityLockReason.None;
        if (!hasPotentialReason && !_monitor.HasFreshWeakEvidence())
            CancelLockChecks();
    }

    private void Act(ProximityLockReason reason, Guid? device, int? rssi)
    {
        if (_strategy.LocksSession())
            _workstation.LockAsConfigured(_lockOptions);
        else
            _workstation.TurnOffDisplay();

        _actedWith = _strategy;
        var locked = new AutomaticLock(reason, _strategy, device, rssi, _workstation.IsSimulated);
        _next.Current.AutomaticallyLocked?.Invoke(locked);
        _reactions.AutomaticallyLocked(locked);
    }

    private void OnUserReturned(PresenceUpdate update)
    {
        if (_actedWith is not { } acted)
            return;

        _actedWith = null;
        if (!acted.LocksSession() && _unlockEnabled)
            _workstation.WakeDisplay();
        _reactions.UserReturned(update);
    }

    private void CancelLockChecks()
    {
        _lockChecksActive = false;
        _pendingLockDevice = null;
        _pendingLockRssi = null;
    }
}
