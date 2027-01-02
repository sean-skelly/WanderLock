namespace WanderLock.Proximity;


/// <summary>
/// The aggregate state after a presence change: whether the PC counts as attended (<see cref="IsBack"/>)
/// and whether the lock rule is met (<see cref="IsAway"/>), with the device and RSSI that caused it, if any.
/// </summary>
/// <param name="DeviceIsClose"><paramref name="Device"/> came back, or was seen close again although it was already present
/// (after a display wake or a short dropout), so that the unlock path can run again. It is not what made
/// <paramref name="IsAway"/> hold.</param>
public sealed record PresenceUpdate(bool IsBack, bool IsAway, Guid? Device, int? Rssi,
    bool DeviceIsClose = false);

/// <summary>What the monitor holds about one device's presence.</summary>
public enum DevicePresence
{
    /// <summary>Close, or newly monitored (the benefit of the doubt, as on macOS).</summary>
    Present,
    /// <summary>Measured weak for the Away After time, or its signal was lost.</summary>
    Away,
    /// <summary>
    /// Monitoring was suspended, and since then the device hasn't been seen close, nor weak or silent for long enough to
    /// count as away. It satisfies neither the unlock rule nor the lock rule.
    /// </summary>
    Unknown,
}

/// <summary>A monitored device as it stands now.</summary>
/// <param name="Rssi">Its smoothed signal, or null without a current reading.</param>
public sealed record DeviceReading(Guid Device, DevicePresence Presence, int? Rssi);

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
/// <param name="clock">Monotonic time source.</param>
/// <param name="settings">Thresholds, delays and device logic; a copy is taken.</param>
public sealed class ProximityMonitor(Func<TimeSpan> clock, Settings settings)
{
    private sealed class DeviceState(TimeSpan now, TimeSpan signalTimeout)
    {
        public DevicePresence Status { get; set; } = DevicePresence.Present;

        /// <summary>Whether it was close (or newly monitored) since monitoring was last suspended.</summary>
        public bool WasPresent { get; set; } = true;

        public ProximityEvidence Evidence { get; set; } = new(startedAt: now);
        public int? LastRssi { get; set; }
        public TimeSpan? AwayDeadline { get; set; }
        public TimeSpan? SignalDeadline { get; set; } = now + signalTimeout;
    }

    private readonly Func<TimeSpan> _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly Dictionary<Guid, DeviceState> _states = [];
    private Settings _settings = ValidCopy(settings); // a copy, used instead of the parameter: later edits to the caller's object don't leak in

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
    public bool IsAway { get; private set; }

    /// <summary>
    /// Whether the lock rule is met and the monitor saw a device leave: one that is away was present since monitoring was
    /// last suspended. Otherwise the device may have left before or during the suspension, or be beside the PC without
    /// being heard. That is enough to lock, but it is no new departure, and doesn't count as going away for Win+L.
    /// </summary>
    public bool SawDeparture { get; private set; }

    /// <summary>
    /// Whether the lock rule isn't met, whatever became of the devices whose presence is unknown. False after a
    /// suspension until enough devices have been seen close.
    /// </summary>
    public bool IsKnownNotAway => _states.Count == 0 || (_settings.AwayDeviceRule == AwayDeviceRule.AllAway
        ? _states.Values.Any(s => s.Status == DevicePresence.Present)
        : _states.Values.All(s => s.Status == DevicePresence.Present));

    public IReadOnlyCollection<Guid> MonitoredDevices => _states.Keys;

    /// <summary>The monitor's monotonic time, which the rest of the decision path (the engine) times itself by.</summary>
    public TimeSpan Now => _clock();

    /// <summary>Whether monitoring is suspended (system sleep, Bluetooth off).</summary>
    public bool IsSuspended { get; private set; }

    /// <summary>
    /// Whether a monitored device's presence is unknown since monitoring was last suspended (<see cref="DevicePresence.Unknown"/>).
    /// </summary>
    public bool HasUnseenDevices => _states.Values.Any(s => s.Status == DevicePresence.Unknown);

    /// <summary>
    /// Stop monitoring for system sleep or Bluetooth off (macOS suspendMonitoringForSystemSleep):
    /// discard every device's evidence and deadlines and mark nothing present, without notifying.
    /// Samples are ignored until <see cref="Resume"/>, and then each device's presence is unknown at first.
    /// </summary>
    public void Suspend()
    {
        IsSuspended = true;
        foreach (var state in _states.Values)
            ResetForSuspend(state);
        Presence = false;
        IsAway = false;
        SawDeparture = false;
    }

    /// <summary>
    /// Accept samples again after <see cref="Suspend"/>. The times start now: a device that is weak for the Away After
    /// time, or silent for the No-Signal Timeout, counts as away even if it isn't seen close first (unlike macOS).
    /// </summary>
    public void Resume()
    {
        if (!IsSuspended)
            return;
        IsSuspended = false;
        var now = _clock();
        foreach (var state in _states.Values)
        {
            state.Evidence = new ProximityEvidence(startedAt: now);
            state.SignalDeadline = now + _settings.SignalTimeoutDuration;
        }
    }

    /// <summary>Strongest filtered RSSI among monitored devices with a current reading, or null.</summary>
    public int? BestRssi => _states.Values.Max(s => s.LastRssi);

    /// <summary>
    /// How long a monitored device has been silent (<see cref="ProximityEvidence.SilentFor"/>); null if that isn't known
    /// or it isn't monitored.
    /// </summary>
    public TimeSpan? SilentFor(Guid device) => _states.GetValueOrDefault(device)?.Evidence.SilentFor(_clock());

    /// <summary>Every monitored device as it stands now, for the log.</summary>
    public IReadOnlyList<DeviceReading> Readings =>
        [.. _states.Select(s => new DeviceReading(s.Key, s.Value.Status, s.Value.LastRssi))];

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
    /// <returns>Whether it counts.</returns>
    public bool OnSample(Guid device, int rssi)
    {
        Tick();
        if (IsSuspended || !_states.TryGetValue(device, out var state))
            return false;

        var now = _clock();
        var evidence = state.Evidence;
        var wasStablyClose = evidence.IsStablyClose(now);
        if (!evidence.Observe(rssi, now, _settings.BackRssiThreshold, _settings.AwayRssiThreshold)
            || evidence.FilteredRssi is not { } filtered)
            return false;

        state.LastRssi = filtered;

        if (evidence.IsStablyClose(now))
        {
            if (state.Status != DevicePresence.Present)
                MarkPresent(device, state);
            else if (!wasStablyClose)
            {
                // Fresh close evidence can arrive after a display wake or a short dropout.
                _listener.Current?.Invoke(new PresenceUpdate(Presence, IsAway, device, filtered, DeviceIsClose: true));
            }
        }

        state.SignalDeadline = now + _settings.SignalTimeoutDuration;

        if (filtered >= _settings.AwayRssiThreshold)
            state.AwayDeadline = null;
        else if (state.Status != DevicePresence.Away)
        {
            // Weak again after a gap in which the deadline passed: the gap counts, so it may be due already.
            state.AwayDeadline ??= now + _settings.AwayAfterDuration;
            MarkAwayIfWeakForDelay(device, state, now);
        }
        return true;
    }

    /// <summary>
    /// Fire any due away and signal-loss deadlines, and mark a device present once it has been close for long enough:
    /// that can come true between two samples, and the unlock path, which asks for the evidence, must not find the device
    /// close and away at once.
    /// </summary>
    public void Tick()
    {
        if (IsSuspended)
            return;

        var now = _clock();
        foreach (var (id, state) in _states.ToList())
        {
            if (state.Status != DevicePresence.Present && state.Evidence.IsStablyClose(now))
                MarkPresent(id, state);

            if (state.AwayDeadline is { } awayAt && awayAt <= now)
            {
                state.AwayDeadline = null;
                // A weak sample followed by silence does not prove continued distance: then the next sample decides.
                MarkAwayIfWeakForDelay(id, state, now);
            }

            if (state.SignalDeadline is { } lostAt && lostAt <= now)
            {
                state.SignalDeadline = null;
                var lastRssi = state.LastRssi;
                state.LastRssi = null;
                state.AwayDeadline = null;
                state.Evidence.ExpireSignal();
                if (state.Status != DevicePresence.Away)
                {
                    state.Status = DevicePresence.Away;
                    UpdateAggregate(id, lastRssi, notify: true);
                }
            }
        }
    }

    private void MarkPresent(Guid device, DeviceState state)
    {
        state.Status = DevicePresence.Present;
        state.WasPresent = true;
        UpdateAggregate(device, state.LastRssi, notify: true);
    }

    private void MarkAwayIfWeakForDelay(Guid device, DeviceState state, TimeSpan now)
    {
        if (state.Status == DevicePresence.Away || !state.Evidence.IsWeak(now, _settings.AwayAfterDuration))
            return;
        state.AwayDeadline = null;
        state.Status = DevicePresence.Away;
        UpdateAggregate(device, state.LastRssi, notify: true);
    }

    /// <summary>
    /// Whether the unlock rule is backed by fresh, stable close evidence (not just the initial benefit of the doubt).
    /// </summary>
    public bool HasStableUnlockEvidence() => HasStableUnlockEvidence([.. _states.Values]);

    /// <summary>
    /// <see cref="HasStableUnlockEvidence()"/> among the devices that <paramref name="mayUnlock"/> accepts, leaving out
    /// devices that may only lock (DECISIONS.md 16): with "all close", only the accepted devices need to be close.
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
        return _settings.BackDeviceRule == BackDeviceRule.AllClose
            ? states.All(s => s.Evidence.IsStablyClose(now))
            : states.Any(s => s.Evidence.IsStablyClose(now));
    }

    /// <summary>
    /// The reason to lock automatically now, if any. See <see cref="AutomaticLockSafety.Reason"/>.
    /// </summary>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    /// <param name="protectWhileActive">Whether to require idle before locking (Prevent Locking While PC Is in Use).</param>
    public AwayReason AutomaticLockReason(TimeSpan idle, bool protectWhileActive) =>
        LockReason(idle, protectWhileActive, _settings.LockOnSignalLoss);

    /// <summary>Whether there is a reason to lock if a lost signal counts, whatever the settings say about that.</summary>
    public bool WouldLockOnSignalLoss =>
        LockReason(TimeSpan.Zero, protectWhileActive: false, lockOnSignalLoss: true) != AwayReason.None;

    /// <summary>
    /// Whether the user has left the PC: the app saw a device leave (<see cref="SawDeparture"/>), and the PC hasn't been
    /// used for as long as the app itself would wait before it locks. Whatever the settings say about locking, being in
    /// use counts, and so does a lost signal.
    /// </summary>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    public bool UserHasLeft(TimeSpan idle) =>
        SawDeparture && LockReason(idle, protectWhileActive: true, lockOnSignalLoss: true) != AwayReason.None;

    private AwayReason LockReason(TimeSpan idle, bool protectWhileActive, bool lockOnSignalLoss) =>
        AutomaticLockSafety.Reason(
            [.. _states.Values.Select(s => s.Evidence)],
            requireAllAway: _settings.AwayDeviceRule == AwayDeviceRule.AllAway,
            now: _clock(),
            idle: idle,
            awayDelay: _settings.AwayAfterDuration,
            signalTimeout: _settings.SignalTimeoutDuration,
            lockOnSignalLoss: lockOnSignalLoss,
            protectWhileActive: protectWhileActive,
            inUseFor: _settings.InUseForDuration);

    /// <summary>All of the settings, so that a new one can't be left out and silently keep its default here.</summary>
    private static Settings ValidCopy(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.ValidCopy();
    }

    private static void ResetForSuspend(DeviceState state)
    {
        state.Status = DevicePresence.Unknown;
        state.WasPresent = false;
        state.Evidence = new ProximityEvidence(); // no start time yet: silence while suspended says nothing
        state.LastRssi = null;
        state.AwayDeadline = null;
        state.SignalDeadline = null;
    }

    private void UpdateAggregate(Guid? device, int? rssi, bool notify)
    {
        bool presence, isAway;
        if (_states.Count == 0)
        {
            presence = false;
            isAway = false;
        }
        else
        {
            var states = _states.Values;
            presence = _settings.BackDeviceRule == BackDeviceRule.AllClose
                ? states.All(s => s.Status == DevicePresence.Present)
                : states.Any(s => s.Status == DevicePresence.Present);
            isAway = _settings.AwayDeviceRule == AwayDeviceRule.AllAway
                ? states.All(s => s.Status == DevicePresence.Away)
                : states.Any(s => s.Status == DevicePresence.Away);
        }

        // A departure is news even if the rule was met already, by a device that wasn't seen to leave.
        var sawDeparture = isAway && _states.Values.Any(s => s.Status == DevicePresence.Away && s.WasPresent);
        var isNews = presence != Presence || isAway != IsAway || (sawDeparture && !SawDeparture);
        Presence = presence;
        IsAway = isAway;
        SawDeparture = sawDeparture;
        if (notify && isNews)
        {
            var isClose = device is { } id && _states[id].Status == DevicePresence.Present;
            _listener.Current?.Invoke(new PresenceUpdate(presence, isAway, device, rssi, isClose));
        }
    }
}
