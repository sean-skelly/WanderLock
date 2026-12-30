namespace WanderLock.Proximity;

/// <summary>
/// Why to lock automatically: the device was measured to be far away, or its signal was lost.
/// The names match the macOS app's script event names (<c>away</c>, <c>lost</c>).
/// </summary>
public enum AwayReason
{
    /// <summary>No reason: stay unlocked. Never the reason of an <see cref="AwayAction"/>.</summary>
    None,
    Away,
    Lost,
}

/// <summary>
/// RSSI evidence for one monitored device. Only valid, recent observations may establish proximity.
/// Ported from the macOS app's <c>ProximityEvidence</c>.
/// </summary>
/// <remarks>
/// Times are monotonic (uptime), passed in by the caller, so the class has no clock or timers of its own.
/// RSSI is median-filtered over the last <see cref="WindowSize"/> valid samples.
/// </remarks>
/// <param name="startedAt">When monitoring started. Lets a device that is never seen still time out as lost.</param>
public sealed class ProximityEvidence(TimeSpan? startedAt = null)
{
    /// <summary>
    /// A gap longer than this between valid samples discards the evidence of being close. Weak evidence outlasts it, so
    /// that a distant device, of which only an odd advertisement gets through, still counts as away (unlike macOS).
    /// </summary>
    public static readonly TimeSpan MaximumSampleGap = TimeSpan.FromSeconds(5);

    /// <summary>How long the filtered RSSI must stay at or above the unlock threshold to count as stably close.</summary>
    public static readonly TimeSpan StableCloseDuration = TimeSpan.FromSeconds(0.6);

    /// <summary>Number of samples in the median filter.</summary>
    public const int WindowSize = 5;

    private const int MinimumCloseSamples = 2;

    private readonly List<int> _samples = [with(WindowSize + 1)];
    private TimeSpan? _closeSince;
    private int _closeSampleCount;
    private TimeSpan? _weakSince;
    private TimeSpan? _startedAt = startedAt;

    /// <summary>Time of the last valid sample, or null if none.</summary>
    public TimeSpan? LastSampleAt { get; private set; }

    /// <summary>Median of the recent valid samples, or null if none.</summary>
    public int? FilteredRssi { get; private set; }

    /// <summary>
    /// Whether an RSSI reading is plausible. Zero and positive values are invalid,
    /// and −127 is the "no signal" value Windows reports when a device goes out of range.
    /// </summary>
    public static bool IsValidRssi(int rssi) => rssi is >= -126 and < 0;

    /// <summary>
    /// Record one RSSI sample. Returns false, and changes nothing, if the reading is invalid.
    /// </summary>
    public bool Observe(int rssi, TimeSpan now, int unlockRssi, int lockRssi)
    {
        if (!IsValidRssi(rssi))
            return false;

        if (LastSampleAt is { } last && now - last > MaximumSampleGap)
            DiscardAfterGap();

        _samples.Add(rssi);
        if (_samples.Count > WindowSize)
            _samples.RemoveAt(0);

        var sorted = _samples.Order().ToList();
        var filtered = sorted[(sorted.Count - 1) / 2];
        FilteredRssi = filtered;
        LastSampleAt = now;

        if (filtered >= unlockRssi)
        {
            _closeSince ??= now;
            _closeSampleCount++;
        }
        else
        {
            _closeSince = null;
            _closeSampleCount = 0;
        }

        if (filtered < lockRssi)
            _weakSince ??= now;
        else
            _weakSince = null;

        return true;
    }

    /// <summary>
    /// True when fresh samples have kept the filtered RSSI at or above the unlock threshold
    /// for at least <see cref="StableCloseDuration"/> and at least two samples.
    /// </summary>
    public bool IsStablyClose(TimeSpan now) =>
        _closeSince is { } since
        && _closeSampleCount >= MinimumCloseSamples
        && IsFresh(now)
        && now - since >= StableCloseDuration;

    /// <summary>
    /// True when the filtered RSSI has been below the lock threshold for at least <paramref name="delay"/>, with every
    /// sample in that time weak. Gaps between weak samples count, but silence after the last one only while it is fresh:
    /// a weak sample followed by silence doesn't prove continued distance.
    /// </summary>
    public bool IsWeak(TimeSpan now, TimeSpan delay) =>
        _weakSince is { } since && LastSampleAt is { } last && (IsFresh(now) ? now : last) - since >= delay;

    /// <summary>
    /// <see cref="AwayReason.Away"/> if measured weak for <paramref name="awayDelay"/>;
    /// <see cref="AwayReason.Lost"/> if no valid sample for <paramref name="signalTimeout"/>; otherwise
    /// <see cref="AwayReason.None"/>.
    /// </summary>
    public AwayReason LockReason(TimeSpan now, TimeSpan awayDelay, TimeSpan signalTimeout)
    {
        if (IsWeak(now, awayDelay))
            return AwayReason.Away;
        if (SilentFor(now) >= signalTimeout)
            return AwayReason.Lost;
        return AwayReason.None;
    }

    /// <summary>
    /// How long ago the last valid sample was, or monitoring started if there was none; null after a suspension until
    /// the first sample, as that silence says nothing.
    /// </summary>
    public TimeSpan? SilentFor(TimeSpan now) => now - (LastSampleAt ?? _startedAt);

    /// <summary>
    /// Discard the RSSI evidence after a signal timeout, but keep the last valid time
    /// so that a real, prolonged loss is still detected.
    /// </summary>
    public void ExpireSignal()
    {
        _samples.Clear();
        _closeSince = null;
        _closeSampleCount = 0;
        _weakSince = null;
        FilteredRssi = null;
    }

    /// <summary>Start the median and the close evidence again. If the next sample is weak too, it was weak all along.</summary>
    private void DiscardAfterGap()
    {
        var weakSince = _weakSince;
        ExpireSignal();
        _weakSince = weakSince;
        LastSampleAt = null;
        _startedAt = null;
    }

    private bool IsFresh(TimeSpan now) =>
        LastSampleAt is { } last && now - last <= MaximumSampleGap;
}
