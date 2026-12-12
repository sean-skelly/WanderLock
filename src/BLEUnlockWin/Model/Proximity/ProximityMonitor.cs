namespace BLEUnlockWin.Model.Proximity;

/// <summary>Why the aggregate presence was re-evaluated.</summary>
public enum PresenceReason
{
    /// <summary>A device became stably close.</summary>
    Close,
    /// <summary>A device measured weak for the full Delay to Lock.</summary>
    Away,
    /// <summary>A device had no valid reading for the No-Signal Timeout.</summary>
    Lost,
    /// <summary>The device logic or the monitored set changed.</summary>
    Logic,
}

/// <summary>
/// The aggregate state after a presence change: whether the PC counts as attended (<see cref="ShouldUnlock"/>)
/// and whether the lock rule is met (<see cref="ShouldLock"/>), with the device and RSSI that caused it, if any.
/// </summary>
public sealed record PresenceUpdate(bool ShouldUnlock, bool ShouldLock, PresenceReason Reason, Guid? Device, int? Rssi);

/// <summary>
/// Tracks presence for each monitored device from RSSI samples and combines them with the
/// any/all device rules. Ported from the macOS app's BLE.swift (startMonitor, updateMonitoredState,
/// the per-device proximity and signal timers, updateAggregatePresence).
/// </summary>
/// <remarks>
/// <para>There are no real timers: the macOS "away" and "lost" timers are deadlines that
/// <see cref="Tick"/> checks. <see cref="OnSample"/> ticks first, and the owner should also call
/// <see cref="Tick"/> periodically (about once a second) so deadlines fire without new samples.</para>
/// <para>Not thread-safe: call every member from one thread.</para>
/// <para>Difference from macOS: changing the monitored set keeps existing devices' evidence and only
/// starts newly added devices as present, instead of resetting every device.</para>
/// </remarks>
public sealed class ProximityMonitor
{
    private sealed class DeviceState(TimeSpan now, TimeSpan signalTimeout)
    {
        public bool Present { get; set; } = true;
        public ProximityEvidence Evidence { get; set; } = new(startedAt: now);
        public int? LastRssi { get; set; }
        public TimeSpan? AwayDeadline { get; set; }
        public TimeSpan? SignalDeadline { get; set; } = now + signalTimeout;
    }

    private readonly Func<TimeSpan> _clock;
    private readonly Dictionary<Guid, DeviceState> _states = new();
    private Settings _settings = null!;

    /// <param name="clock">Monotonic time source.</param>
    /// <param name="settings">Thresholds, delays and device logic; a copy is taken.</param>
    public ProximityMonitor(Func<TimeSpan> clock, Settings settings)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        ArgumentNullException.ThrowIfNull(settings);
        ApplySettings(settings);
    }

    /// <summary>
    /// Raised when the aggregate presence changes, and when fresh close evidence arrives
    /// for a device that was already present (so the unlock path can run again).
    /// </summary>
    public event EventHandler<PresenceUpdate>? PresenceUpdated;

    /// <summary>Whether the unlock rule is met: the PC counts as attended.</summary>
    public bool Presence { get; private set; }

    /// <summary>Whether the lock rule is met. The lock itself still depends on <see cref="AutomaticLockReason"/>.</summary>
    public bool ShouldLock { get; private set; }

    public IReadOnlyCollection<Guid> MonitoredDevices => _states.Keys;

    /// <summary>Whether monitoring is suspended (system sleep, Bluetooth off).</summary>
    public bool IsSuspended { get; private set; }

    /// <summary>
    /// Stop monitoring for system sleep or Bluetooth off (macOS suspendMonitoringForSystemSleep):
    /// discard every device's evidence and deadlines and mark nothing present, without notifying.
    /// Samples are ignored until <see cref="Resume"/>. Afterwards a device must be seen close again
    /// before it can cause a lock, and a device that stays silent is never counted as lost.
    /// </summary>
    public void Suspend()
    {
        IsSuspended = true;
        foreach (var state in _states.Values)
            ResetForSuspend(state);
        Presence = false;
        ShouldLock = false;
    }

    /// <summary>Accept samples again after <see cref="Suspend"/>.</summary>
    public void Resume() => IsSuspended = false;

    /// <summary>Strongest filtered RSSI among monitored devices with a current reading, or null.</summary>
    public int? BestRssi => _states.Values.Max(s => s.LastRssi);

    /// <summary>
    /// Apply new settings. A change of device logic re-evaluates presence and notifies with <see cref="PresenceReason.Logic"/>.
    /// </summary>
    public void Configure(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ApplySettings(settings);
        UpdateAggregate(PresenceReason.Logic, device: null, rssi: null, notify: true);
    }

    /// <summary>
    /// Replace the monitored set. New devices start present (as on macOS); existing devices keep their evidence.
    /// Removing devices re-evaluates presence and notifies if it changed.
    /// </summary>
    public void SetMonitoredDevices(IEnumerable<Guid> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        Tick();

        var now = _clock();
        var wanted = devices.ToHashSet();
        var removedAny = false;

        foreach (var id in _states.Keys.Where(id => !wanted.Contains(id)).ToList())
            removedAny |= _states.Remove(id);

        foreach (var id in wanted.Where(id => !_states.ContainsKey(id)))
        {
            var state = new DeviceState(now, _settings.SignalTimeoutDuration);
            if (IsSuspended)
                ResetForSuspend(state);
            _states[id] = state;
        }

        UpdateAggregate(PresenceReason.Logic, device: null, rssi: null, notify: removedAny);
    }

    /// <summary>
    /// Record an RSSI sample for a device. Samples for unmonitored devices and invalid readings are ignored.
    /// </summary>
    public void OnSample(Guid device, int rssi)
    {
        Tick();
        if (IsSuspended || !_states.TryGetValue(device, out var state))
            return;

        var now = _clock();
        var evidence = state.Evidence;
        var wasStablyClose = evidence.IsStablyClose(now);
        if (!evidence.Observe(rssi, now, _settings.UnlockRssiThreshold, _settings.LockRssiThreshold)
            || evidence.FilteredRssi is not { } filtered)
            return;

        state.LastRssi = filtered;

        if (evidence.IsStablyClose(now))
        {
            if (!state.Present)
            {
                state.Present = true;
                UpdateAggregate(PresenceReason.Close, device, filtered, notify: true);
            }
            else if (!wasStablyClose)
            {
                // Fresh close evidence can arrive after a display wake or a short dropout.
                PresenceUpdated?.Invoke(this, new PresenceUpdate(Presence, ShouldLock, PresenceReason.Close, device, filtered));
            }
        }

        if (filtered >= _settings.LockRssiThreshold)
            state.AwayDeadline = null;
        else if (state.Present && state.AwayDeadline is null)
            state.AwayDeadline = now + _settings.DelayToLockDuration;

        state.SignalDeadline = now + _settings.SignalTimeoutDuration;
    }

    /// <summary>
    /// Fire any due away and signal-loss deadlines.
    /// </summary>
    public void Tick()
    {
        if (IsSuspended)
            return;

        var now = _clock();
        foreach (var (id, state) in _states.ToList())
        {
            if (state.AwayDeadline is { } awayAt && awayAt <= now)
            {
                state.AwayDeadline = null;
                // A weak sample followed by silence does not prove continued distance.
                if (state.Evidence.IsWeak(now, _settings.DelayToLockDuration))
                {
                    state.Present = false;
                    UpdateAggregate(PresenceReason.Away, id, state.LastRssi, notify: true);
                }
            }

            if (state.SignalDeadline is { } lostAt && lostAt <= now)
            {
                state.SignalDeadline = null;
                var lastRssi = state.LastRssi;
                state.LastRssi = null;
                state.AwayDeadline = null;
                state.Evidence.ExpireSignal();
                if (state.Present)
                {
                    state.Present = false;
                    UpdateAggregate(PresenceReason.Lost, id, lastRssi, notify: true);
                }
            }
        }
    }

    /// <summary>
    /// Whether the unlock rule is backed by fresh, stable close evidence (not just the initial benefit of the doubt).
    /// </summary>
    public bool HasStableUnlockEvidence()
    {
        if (_states.Count == 0)
            return false;
        var now = _clock();
        return _settings.UnlockDeviceLogic == UnlockDeviceLogic.AllClose
            ? _states.Values.All(s => s.Evidence.IsStablyClose(now))
            : _states.Values.Any(s => s.Evidence.IsStablyClose(now));
    }

    /// <summary>Whether any monitored device is currently measuring weak (an away delay may be running).</summary>
    public bool HasFreshWeakEvidence()
    {
        var now = _clock();
        return _states.Values.Any(s => s.Evidence.IsWeak(now, TimeSpan.Zero));
    }

    /// <summary>
    /// The reason to lock automatically now, or null. See <see cref="AutomaticLockSafety.Reason"/>.
    /// </summary>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    /// <param name="protectWhileActive">Whether to require idle before locking (Prevent Locking While in Use).</param>
    public ProximityLockReason? AutomaticLockReason(TimeSpan idle, bool protectWhileActive) =>
        AutomaticLockSafety.Reason(
            _states.Values.Select(s => s.Evidence).ToList(),
            requireAllAway: _settings.LockDeviceLogic == LockDeviceLogic.AllAway,
            now: _clock(),
            idle: idle,
            awayDelay: _settings.DelayToLockDuration,
            signalTimeout: _settings.SignalTimeoutDuration,
            lockOnSignalLoss: _settings.LockOnSignalLoss,
            protectWhileActive: protectWhileActive);

    private void ApplySettings(Settings settings)
    {
        settings.Validate();
        _settings = new Settings
        {
            UnlockRssiThreshold = settings.UnlockRssiThreshold,
            LockRssiThreshold = settings.LockRssiThreshold,
            DelayToLock = settings.DelayToLock,
            SignalTimeout = settings.SignalTimeout,
            LockOnSignalLoss = settings.LockOnSignalLoss,
            PreventLockWhileActive = settings.PreventLockWhileActive,
            UnlockDeviceLogic = settings.UnlockDeviceLogic,
            LockDeviceLogic = settings.LockDeviceLogic,
        };
    }

    private static void ResetForSuspend(DeviceState state)
    {
        state.Present = false;
        state.Evidence = new ProximityEvidence(); // no start time: silence after wake is never "lost"
        state.LastRssi = null;
        state.AwayDeadline = null;
        state.SignalDeadline = null;
    }

    private void UpdateAggregate(PresenceReason reason, Guid? device, int? rssi, bool notify)
    {
        bool presence, shouldLock;
        if (_states.Count == 0)
        {
            presence = false;
            shouldLock = false;
        }
        else
        {
            var states = _states.Values;
            presence = _settings.UnlockDeviceLogic == UnlockDeviceLogic.AllClose
                ? states.All(s => s.Present)
                : states.Any(s => s.Present);
            shouldLock = _settings.LockDeviceLogic == LockDeviceLogic.AllAway
                ? states.All(s => !s.Present)
                : states.Any(s => !s.Present);
        }

        if (presence == Presence && shouldLock == ShouldLock)
            return;

        Presence = presence;
        ShouldLock = shouldLock;
        if (notify)
            PresenceUpdated?.Invoke(this, new PresenceUpdate(presence, shouldLock, reason, device, rssi));
    }
}
