namespace WanderLock.Services;

/// <summary>
/// Logs for <see cref="LogDetail.Detailed"/> when Identify Nearby Devices becomes available or unavailable, with how many
/// devices it could ask: why it was grey can't be seen afterwards.
/// </summary>
/// <param name="settings">The current settings: the minimum signal, and whether the log is detailed.</param>
/// <param name="clock">Monotonic time source.</param>
public sealed class IdentifyLog(ILog log, NearbyIdentifier identifier, Func<Settings> settings, Func<TimeSpan> clock)
{
    /// <summary>The least time between two lines: a signal around the minimum would write one every second.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly NearbyIdentifier _identifier = identifier ?? throw new ArgumentNullException(nameof(identifier));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly Func<TimeSpan> _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private bool? _reported; // null until the first line since the log became detailed
    private TimeSpan _next;

    /// <summary>Once a second.</summary>
    public void Tick()
    {
        var current = _settings();
        if (current.LogDetail != LogDetail.Detailed)
        {
            _reported = null;
            return;
        }

        var now = _clock();
        if (_identifier.IsRunning || (_reported is not null && now < _next))
            return;

        var count = _identifier.CountToAsk(current.MinimumRssi);
        if (_reported == count > 0)
            return;
        _reported = count > 0;
        _next = now + Interval;

        if (count > 0)
            _log.Detail($"Identify available: {count} {(count == 1 ? "device" : "devices")} to ask");
        else if (current.MinimumRssi is { } minimum && _identifier.CountToAsk(null) is > 0 and var weaker)
            _log.Detail($"Identify unavailable: no devices to ask, {weaker} weaker than the minimum of {minimum} dBm");
        else
            _log.Detail($"Identify unavailable: no devices to ask");
    }
}
