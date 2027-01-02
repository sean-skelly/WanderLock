namespace WanderLock.Services;

/// <summary>
/// Logs the monitored devices' signal: each change between present and away, and for <see cref="LogDetail.Detailed"/>
/// every ten seconds the smoothed signal and the readings behind it, as gaps between them can keep a PC from locking.
/// A lock, a device that goes away and its return also show the last two minutes, to tell a signal that faded from one
/// that dropped out.
/// </summary>
/// <param name="othersHeard">How many other devices were heard lately (<see cref="BleService.DiscoveryWindow"/>). None at
/// all when a signal is lost means that Bluetooth went deaf, not that the device left.</param>
public sealed class SignalLog(ILog log, ProximityMonitor monitor, DeviceNumbers devices, Func<int> othersHeard) : IAutomationReaction
{
    /// <summary>How often the signal itself is logged: about 1 MB a day for one device.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>How far back the signal before a lock or a return goes, one value for each <see cref="Interval"/>.</summary>
    public static readonly TimeSpan TraceLength = TimeSpan.FromMinutes(2);

    /// <summary>One device's smoothed signal over the last <see cref="TraceLength"/>: one value for each second in which
    /// it was heard, in memory only.</summary>
    private sealed class Trace(TimeSpan startedAt)
    {
        private readonly Queue<(TimeSpan At, int Rssi)> _values = [];

        public void Add(int rssi, TimeSpan now)
        {
            while (_values.TryPeek(out var oldest) && now - oldest.At >= TraceLength)
                _values.Dequeue();
            _values.Enqueue((now, rssi));
        }

        /// <summary>The last value of each interval up to now, the oldest first; not from before the start.</summary>
        public string Describe(TimeSpan now)
        {
            var count = Math.Clamp((int)Math.Ceiling((now - startedAt) / Interval), 1, (int)(TraceLength / Interval));
            var values = new int?[count];
            foreach (var (at, rssi) in _values)
            {
                var intervalsAgo = (int)((now - at) / Interval);
                if (intervalsAgo < count)
                    values[count - 1 - intervalsAgo] = rssi;
            }
            return string.Join(", ", values.Select(v => v is { } rssi ? Invariant($"{rssi}") : "none")) + (values.Any(v => v is not null) ? " dBm" : "");
        }
    }

    /// <summary>What was heard from one device since the last line.</summary>
    private sealed class Heard
    {
        /// <summary>Whether anything was heard since the last tick.</summary>
        public bool IsNew { get; set; }

        private int _count;
        private int _strongest;
        private int _weakest;
        private TimeSpan _longestGap;
        private TimeSpan? _lastAt; // kept from line to line, so that a gap across several is seen whole

        public void Add(int rssi, TimeSpan now)
        {
            _longestGap = LongestGap(now);
            _strongest = _count == 0 ? rssi : Math.Max(_strongest, rssi);
            _weakest = _count == 0 ? rssi : Math.Min(_weakest, rssi);
            _count++;
            _lastAt = now;
            IsNew = true;
        }

        /// <summary>Describe it, and start again for the next line.</summary>
        public string Take(TimeSpan now)
        {
            var text = _count == 0
                ? _lastAt is { } last ? Invariant($"no readings for {(now - last).TotalSeconds:0} s") : "no readings yet"
                : Invariant($"{_count} {(_count == 1 ? "reading" : "readings")} {Range}, longest gap {LongestGap(now).TotalSeconds:0} s");
            _count = 0;
            _longestGap = TimeSpan.Zero;
            return text;
        }

        private string Range => _strongest == _weakest ? Invariant($"of {_strongest}") : Invariant($"from {_strongest} to {_weakest}");

        private TimeSpan LongestGap(TimeSpan now) =>
            _lastAt is { } last && now - last > _longestGap ? now - last : _longestGap;
    }

    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly DeviceNumbers _devices = devices ?? throw new ArgumentNullException(nameof(devices));
    private readonly Func<int> _othersHeard = othersHeard ?? throw new ArgumentNullException(nameof(othersHeard));
    private readonly Dictionary<Guid, Heard> _heard = [];
    private Dictionary<Guid, DevicePresence> _reported = [];
    private TimeSpan? _nextSignal;
    private readonly Dictionary<Guid, Trace> _traces = [];
    private TimeSpan? _tracedAt;

    /// <summary>A reading of a monitored device that counts for its presence.</summary>
    public void OnSample(RssiSample sample) => HeardFrom(sample.Device).Add(sample.Rssi, _monitor.Now);

    /// <summary>Monitoring is suspended (sleep, Bluetooth off): the silence until it resumes says nothing about a device.</summary>
    public void Suspend()
    {
        _heard.Clear();
        _traces.Clear();
        _nextSignal = null;
    }

    public void AutomaticallyLocked(AwayAction locked) => LogTrace();

    public void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay) => LogTrace();

    public void SessionLocked(bool byApp, bool userHadLeft)
    {
        if (!byApp) // the app's own showed it already
            LogTrace();
    }

    /// <summary>Once a second, after the engine's tick.</summary>
    public void Tick()
    {
        if (_monitor.IsSuspended)
            return;

        var readings = _monitor.Readings;
        AddToTraces(readings);
        var someoneLeft = false;
        var leftOrCameBack = false;
        foreach (var reading in readings)
        {
            if (_reported.TryGetValue(reading.Device, out var before) && before == reading.Presence)
                continue;
            var isLost = reading is { Presence: DevicePresence.Away, Rssi: null };
            _log.Info($"{_devices.Of(reading.Device)} {Describe(reading.Presence)}, {Signal(reading.Rssi)}{(isLost ? $"; {OthersHeard()}" : "")}");
            someoneLeft |= reading.Presence == DevicePresence.Away;
            leftOrCameBack |= reading.Presence == DevicePresence.Away || before == DevicePresence.Away;
        }
        if (someoneLeft && !_monitor.IsAway)
            _log.Info($"Not enough to lock with this device rule: another device doesn't count as away");
        if (leftOrCameBack)
            LogTrace();
        _reported = readings.ToDictionary(r => r.Device, r => r.Presence);
        foreach (var id in _heard.Keys.Where(id => !_reported.ContainsKey(id)).ToList())
            _heard.Remove(id);
        foreach (var id in _traces.Keys.Where(id => !_reported.ContainsKey(id)).ToList())
            _traces.Remove(id);

        LogSignal(readings);
    }

    private void AddToTraces(IReadOnlyList<DeviceReading> readings)
    {
        var now = _monitor.Now;
        foreach (var reading in readings)
        {
            if (!_traces.TryGetValue(reading.Device, out var trace))
                _traces[reading.Device] = trace = new Trace(now);
            var heard = HeardFrom(reading.Device);
            if (heard.IsNew && reading.Rssi is { } rssi)
                trace.Add(rssi, now);
            heard.IsNew = false;
        }
    }

    /// <summary>Not twice for what belongs together, such as a lost signal and the lock because of it.</summary>
    private void LogTrace()
    {
        var now = _monitor.Now;
        if (_traces.Count == 0 || now - _tracedAt < Interval)
            return;
        _tracedAt = now;
        _log.Info($"Signal before, every {Interval.TotalSeconds:0} s: {string.Join("; ", _traces.Select(t => $"{_devices.Of(t.Key)} {t.Value.Describe(now)}"))}");
    }

    private string OthersHeard()
    {
        var others = _othersHeard();
        var count = others switch
        {
            0 => "no other device",
            1 => "1 other device",
            _ => Invariant($"{others} other devices"),
        };
        return Invariant($"{count} heard in the last {BleService.DiscoveryWindow.TotalSeconds:0} s");
    }

    private void LogSignal(IReadOnlyList<DeviceReading> readings)
    {
        var now = _monitor.Now;
        _nextSignal ??= now + Interval;
        if (now < _nextSignal)
            return;
        _nextSignal = now + Interval;
        if (readings.Count > 0)
            _log.Detail($"Signal: {string.Join("; ", readings.Select(r => $"{_devices.Of(r.Device)} {Signal(r.Rssi)} ({r.Presence.ToString().ToLowerInvariant()}), {HeardFrom(r.Device).Take(now)}"))}");
    }

    private Heard HeardFrom(Guid device)
    {
        if (!_heard.TryGetValue(device, out var heard))
            _heard[device] = heard = new Heard();
        return heard;
    }

    private static string Describe(DevicePresence presence) => presence switch
    {
        DevicePresence.Present => "counts as present",
        DevicePresence.Away => "counts as away",
        _ => "not seen again yet",
    };

    private static string Signal(int? rssi) => rssi is { } value ? Invariant($"{value} dBm") : "no signal";

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);
}
