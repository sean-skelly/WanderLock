namespace BLEUnlock.Proximity;


/// <summary>
/// The aggregate state after a presence change: whether the PC counts as attended (<see cref="ShouldUnlock"/>)
/// and whether the lock rule is met (<see cref="ShouldLock"/>), with the device and RSSI that caused it, if any.
/// </summary>
/// <param name="FreshCloseEvidenceOnly">The rules' outcome didn't change: <paramref name="Device"/>, already present,
/// was seen close again (after a display wake or a short dropout), so the unlock path can run again. It is not what
/// made <paramref name="ShouldLock"/> hold.</param>
public sealed record PresenceUpdate(bool ShouldUnlock, bool ShouldLock, Guid? Device, int? Rssi,
    bool FreshCloseEvidenceOnly = false);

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
    /// <summary>What the monitor holds about one device's presence.</summary>
    private enum DevicePresence
    {
        /// <summary>Close, or newly monitored (the benefit of the doubt, as on macOS).</summary>
        Present,
        /// <summary>Measured weak for the Delay to Lock, or its signal was lost.</summary>
        Away,
        /// <summary>
        /// Not seen close since monitoring was suspended: neither close nor away, so it can't satisfy the unlock rule,
        /// nor the lock rule (and with it "the device went away" for Lock Screen Now and Win+L). Only being seen close ends it.
        /// </summary>
        Unknown,
    }

    private sealed class DeviceState(TimeSpan now, TimeSpan signalTimeout)
    {
        public DevicePresence Status { get; set; } = DevicePresence.Present;
        public ProximityEvidence Evidence { get; set; } = new(startedAt: now);
        public int? LastRssi { get; set; }
        public TimeSpan? AwayDeadline { get; set; }
        public TimeSpan? SignalDeadline { get; set; } = now + signalTimeout;
    }

    private readonly Func<TimeSpan> _clock;
    private readonly Dictionary<Guid, DeviceState> _states = [];
    private Settings _settings; // a copy: later edits to the caller's object don't leak in

    /// <param name="clock">Monotonic time source.</param>
    /// <param name="settings">Thresholds, delays and device logic; a copy is taken.</param>
    public ProximityMonitor(Func<TimeSpan> clock, Settings settings)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = ValidCopy(settings);
    }

    private readonly SingleListener<Action<PresenceUpdate>> _listener = new();

    /// <summary>
    /// Report to the one listener (the engine, the next step of the decision path) when the aggregate presence
    /// changes, and when fresh close evidence arrives for a device that was already present (so the unlock path can
    /// run again), until the returned handle is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    public IDisposable Listen(Action<PresenceUpdate> presenceUpdated) => _listener.Listen(presenceUpdated);

    /// <summary>Whether the unlock rule is met: the PC counts as attended.</summary>
    public bool Presence { get; private set; }

    /// <summary>Whether the lock rule is met. The lock itself still depends on <see cref="AutomaticLockReason"/>.</summary>
    public bool ShouldLock { get; private set; }

    public IReadOnlyCollection<Guid> MonitoredDevices => _states.Keys;

    /// <summary>The monitor's monotonic time, which the rest of the decision path (the engine) times itself by.</summary>
    public TimeSpan Now => _clock();

    /// <summary>Whether monitoring is suspended (system sleep, Bluetooth off).</summary>
    public bool IsSuspended { get; private set; }

    /// <summary>
    /// Whether a monitored device hasn't been seen close since monitoring was last suspended: its presence is unknown.
    /// </summary>
    public bool HasUnseenDevices => _states.Values.Any(s => s.Status == DevicePresence.Unknown);

    /// <summary>
    /// Stop monitoring for system sleep or Bluetooth off (macOS suspendMonitoringForSystemSleep):
    /// discard every device's evidence and deadlines and mark nothing present, without notifying.
    /// Samples are ignored until <see cref="Resume"/>. Afterwards a device must be seen close again
    /// before it can cause a lock, and a device that stays silent is never counted as lost. Until then it
    /// counts as neither close nor away, so waking can't pass for the device going away and coming back.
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
    /// Apply new settings. A change of device logic re-evaluates presence and notifies if it changes.
    /// </summary>
    public void Configure(Settings settings)
    {
        _settings = ValidCopy(settings);
        UpdateAggregate(device: null, rssi: null, notify: true);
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

        UpdateAggregate(device: null, rssi: null, notify: removedAny);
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
            if (state.Status != DevicePresence.Present)
            {
                state.Status = DevicePresence.Present;
                UpdateAggregate(device, filtered, notify: true);
            }
            else if (!wasStablyClose)
            {
                // Fresh close evidence can arrive after a display wake or a short dropout.
                _listener.Current?.Invoke(new PresenceUpdate(Presence, ShouldLock, device, filtered, FreshCloseEvidenceOnly: true));
            }
        }

        if (filtered >= _settings.LockRssiThreshold)
            state.AwayDeadline = null;
        else if (state.Status == DevicePresence.Present && state.AwayDeadline is null)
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
                    state.Status = DevicePresence.Away;
                    UpdateAggregate(id, state.LastRssi, notify: true);
                }
            }

            if (state.SignalDeadline is { } lostAt && lostAt <= now)
            {
                state.SignalDeadline = null;
                var lastRssi = state.LastRssi;
                state.LastRssi = null;
                state.AwayDeadline = null;
                state.Evidence.ExpireSignal();
                if (state.Status == DevicePresence.Present)
                {
                    state.Status = DevicePresence.Away;
                    UpdateAggregate(id, lastRssi, notify: true);
                }
            }
        }
    }

    /// <summary>
    /// Whether the unlock rule is backed by fresh, stable close evidence (not just the initial benefit of the doubt).
    /// </summary>
    public bool HasStableUnlockEvidence() => HasStableUnlockEvidence([.. _states.Values]);

    /// <summary>
    /// <see cref="HasStableUnlockEvidence()"/> among the devices that <paramref name="mayUnlock"/> accepts, leaving out
    /// devices that may only lock (PLAN §6 decision 16): with "all close", only the accepted devices need to be close.
    /// A stably close device is always present, so this also means the unlock rule holds among them.
    /// </summary>
    public bool MayUnlock(Func<Guid, bool> mayUnlock)
    {
        ArgumentNullException.ThrowIfNull(mayUnlock);
        return HasStableUnlockEvidence([.. _states.Where(s => mayUnlock(s.Key)).Select(s => s.Value)]);
    }

    /// <summary>The strongest stably close device that <paramref name="mayUnlock"/> accepts, with its smoothed RSSI.</summary>
    public (Guid Device, int Rssi)? StrongestUnlockingDevice(Func<Guid, bool> mayUnlock)
    {
        ArgumentNullException.ThrowIfNull(mayUnlock);
        var now = _clock();
        return _states
            .Where(s => mayUnlock(s.Key) && s.Value.Evidence.IsStablyClose(now) && s.Value.LastRssi is not null)
            .Select(s => ((Guid Device, int Rssi)?)(s.Key, s.Value.LastRssi!.Value))
            .MaxBy(s => s!.Value.Rssi);
    }

    private bool HasStableUnlockEvidence(List<DeviceState> states)
    {
        if (states.Count == 0)
            return false;
        var now = _clock();
        return _settings.UnlockDeviceLogic == UnlockDeviceLogic.AllClose
            ? states.All(s => s.Evidence.IsStablyClose(now))
            : states.Any(s => s.Evidence.IsStablyClose(now));
    }

    /// <summary>Whether any monitored device is currently measuring weak (an away delay may be running).</summary>
    public bool HasFreshWeakEvidence()
    {
        var now = _clock();
        return _states.Values.Any(s => s.Evidence.IsWeak(now, TimeSpan.Zero));
    }

    /// <summary>
    /// The reason to lock automatically now, if any. See <see cref="AutomaticLockSafety.Reason"/>.
    /// </summary>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    /// <param name="protectWhileActive">Whether to require idle before locking (Prevent Locking While in Use).</param>
    public ProximityLockReason AutomaticLockReason(TimeSpan idle, bool protectWhileActive) =>
        AutomaticLockSafety.Reason(
            [.. _states.Values.Select(s => s.Evidence)],
            requireAllAway: _settings.LockDeviceLogic == LockDeviceLogic.AllAway,
            now: _clock(),
            idle: idle,
            awayDelay: _settings.DelayToLockDuration,
            signalTimeout: _settings.SignalTimeoutDuration,
            lockOnSignalLoss: _settings.LockOnSignalLoss,
            protectWhileActive: protectWhileActive);

    /// <summary>All of the settings, so that a new one can't be left out and silently keep its default here.</summary>
    private static Settings ValidCopy(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        return settings.Clone();
    }

    private static void ResetForSuspend(DeviceState state)
    {
        state.Status = DevicePresence.Unknown;
        state.Evidence = new ProximityEvidence(); // no start time: silence after wake is never "lost"
        state.LastRssi = null;
        state.AwayDeadline = null;
        state.SignalDeadline = null;
    }

    private void UpdateAggregate(Guid? device, int? rssi, bool notify)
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
                ? states.All(s => s.Status == DevicePresence.Present)
                : states.Any(s => s.Status == DevicePresence.Present);
            shouldLock = _settings.LockDeviceLogic == LockDeviceLogic.AllAway
                ? states.All(s => s.Status == DevicePresence.Away)
                : states.Any(s => s.Status == DevicePresence.Away);
        }

        if (presence == Presence && shouldLock == ShouldLock)
            return;

        Presence = presence;
        ShouldLock = shouldLock;
        if (notify)
            _listener.Current?.Invoke(new PresenceUpdate(presence, shouldLock, device, rssi));
    }
}
