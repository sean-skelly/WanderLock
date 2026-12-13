namespace BLEUnlockWin.Model.Proximity;

/// <summary>
/// An automatic lock (or screen blank) that the engine performed.
/// </summary>
public sealed record AutomaticLockEventArgs(ProximityLockReason Reason, UnlockStrategy Strategy, Guid? Device, int? Rssi,
    bool IsSimulated = false);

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
/// </remarks>
public sealed class ProximityAutomationEngine : IDisposable
{
    private readonly ProximityMonitor _monitor;
    private readonly IIdleTimeSource _idle;
    private readonly IWorkstation _workstation;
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

    public ProximityAutomationEngine(ProximityMonitor monitor, IIdleTimeSource idle, IWorkstation workstation, Settings settings)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        ArgumentNullException.ThrowIfNull(settings);
        ApplySettings(settings);
        _monitor.PresenceUpdated += OnPresenceUpdated;
    }

    /// <summary>Raised after the engine locked the PC or blanked the screen.</summary>
    public event EventHandler<AutomaticLockEventArgs>? AutomaticallyLocked;

    /// <summary>Raised when stable close evidence arrives after an automatic lock or blank.</summary>
    public event EventHandler<PresenceUpdate>? UserReturned;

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
        _monitor.PresenceUpdated -= OnPresenceUpdated;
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

    private void OnPresenceUpdated(object? sender, PresenceUpdate update)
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
        if (reason is { } confirmed)
        {
            var device = _pendingLockDevice;
            var rssi = _pendingLockRssi;
            CancelLockChecks();
            Act(confirmed, device, rssi);
            return;
        }

        // Keep checking while an away delay is still running, or while activity protection is only
        // deferring an already-confirmed lock. Otherwise stop: nothing will change until the next update.
        var hasPotentialReason = _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false) is not null;
        if (!hasPotentialReason && !_monitor.HasFreshWeakEvidence())
            CancelLockChecks();
    }

    private void Act(ProximityLockReason reason, Guid? device, int? rssi)
    {
        if (_strategy == UnlockStrategy.BlankScreen)
            _workstation.TurnOffDisplay();
        else
            LockScreen.Perform(_workstation, _lockOptions);

        _actedWith = _strategy;
        AutomaticallyLocked?.Invoke(this, new AutomaticLockEventArgs(reason, _strategy, device, rssi, _workstation.IsSimulated));
    }

    private void OnUserReturned(PresenceUpdate update)
    {
        if (_actedWith is not { } acted)
            return;

        _actedWith = null;
        if (acted == UnlockStrategy.BlankScreen && _unlockEnabled)
            _workstation.WakeDisplay();
        UserReturned?.Invoke(this, update);
    }

    private void CancelLockChecks()
    {
        _lockChecksActive = false;
        _pendingLockDevice = null;
        _pendingLockRssi = null;
    }
}
