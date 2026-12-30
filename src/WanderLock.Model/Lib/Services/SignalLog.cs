namespace WanderLock.Services;

/// <summary>
/// Logs the monitored devices' signal: each change between present and away, and for <see cref="LogDetail.Detailed"/>
/// every ten seconds the smoothed signal and the readings behind it, as gaps between them can keep a PC from locking.
/// </summary>
public sealed class SignalLog(ILog log, ProximityMonitor monitor, DeviceNumbers devices)
{
    /// <summary>How often the signal itself is logged: about 1 MB a day for one device.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>What was heard from one device since the last line.</summary>
    private sealed class Heard
    {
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
    private readonly Dictionary<Guid, Heard> _heard = [];
    private Dictionary<Guid, DevicePresence> _reported = [];
    private TimeSpan? _nextSignal;

    /// <summary>A reading of a monitored device that counts for its presence.</summary>
    public void OnSample(RssiSample sample) => HeardFrom(sample.Device).Add(sample.Rssi, _monitor.Now);

    /// <summary>Monitoring is suspended (sleep, Bluetooth off): the silence until it resumes says nothing about a device.</summary>
    public void Suspend()
    {
        _heard.Clear();
        _nextSignal = null;
    }

    /// <summary>Once a second, after the engine's tick.</summary>
    public void Tick()
    {
        if (_monitor.IsSuspended)
            return;

        var readings = _monitor.Readings;
        var someoneLeft = false;
        foreach (var reading in readings)
        {
            if (_reported.TryGetValue(reading.Device, out var before) && before == reading.Presence)
                continue;
            _log.Info($"{_devices.Of(reading.Device)} {Describe(reading.Presence)}, {Signal(reading.Rssi)}");
            someoneLeft |= reading.Presence == DevicePresence.Away;
        }
        if (someoneLeft && !_monitor.IsAway)
            _log.Info($"Not enough to lock with this device rule: another device doesn't count as away");
        _reported = readings.ToDictionary(r => r.Device, r => r.Presence);
        foreach (var id in _heard.Keys.Where(id => !_reported.ContainsKey(id)).ToList())
            _heard.Remove(id);

        LogSignal(readings);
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
