namespace WanderLock.Proximity;

/// <summary>
/// Decides whether the PC may be locked automatically, combining every monitored device's evidence.
/// Ported from the macOS app's <c>AutomaticLockSafety</c>.
/// </summary>
public static class AutomaticLockSafety
{
    /// <summary>
    /// The reason to lock now; <see cref="AwayReason.None"/> to stay unlocked.
    /// </summary>
    /// <param name="evidence">Evidence for each monitored device. No devices never locks.</param>
    /// <param name="requireAllAway">True: every device must be away or lost ("all away"). False: any one is enough ("any away").</param>
    /// <param name="now">Current monotonic time.</param>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    /// <param name="awayDelay">How long a device must measure weak before it counts as away (Away After).</param>
    /// <param name="signalTimeout">How long without a valid sample before a device counts as lost (No-Signal Timeout).</param>
    /// <param name="lockOnSignalLoss">False treats a lost signal as unknown rather than departure (macOS "Do Not Lock"):
    /// some phones stop advertising while asleep.</param>
    /// <param name="protectWhileActive">Prevent locking while the PC is in use: require idle of at least the away delay
    /// (or, for a lost signal, the longer of the two timeouts), and of at least <paramref name="inUseFor"/>.</param>
    /// <param name="inUseFor">How long after the last input the PC still counts as in use (Prevent Locking While PC Is in
    /// Use). The other times stay the minimum: whoever leaves stops typing before the signal gets weak, so they delay nothing.</param>
    public static AwayReason Reason(
        IReadOnlyCollection<ProximityEvidence> evidence,
        bool requireAllAway,
        TimeSpan now,
        TimeSpan idle,
        TimeSpan awayDelay,
        TimeSpan signalTimeout,
        bool lockOnSignalLoss = true,
        bool protectWhileActive = false,
        TimeSpan inUseFor = default)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (evidence.Count == 0)
            return AwayReason.None;

        var reasons = evidence
            .Select(e => e.LockReason(now, awayDelay, signalTimeout))
            .Select(r => r == AwayReason.Lost && !lockOnSignalLoss ? AwayReason.None : r)
            .ToList();

        // All away: every device needs a reason. Any away: one is enough.
        if (requireAllAway ? reasons.Contains(AwayReason.None) : reasons.All(r => r == AwayReason.None))
            return AwayReason.None;

        // All away: any lost device makes the departure "lost". Any away: a measured departure wins.
        var reason = requireAllAway
            ? (reasons.Contains(AwayReason.Lost) ? AwayReason.Lost : AwayReason.Away)
            : (reasons.Contains(AwayReason.Away) ? AwayReason.Away : AwayReason.Lost);

        if (protectWhileActive)
        {
            var idleRequired = reason == AwayReason.Lost
                ? (signalTimeout > awayDelay ? signalTimeout : awayDelay)
                : awayDelay;
            if (idle < idleRequired || idle < inUseFor)
                return AwayReason.None;
        }

        return reason;
    }
}
