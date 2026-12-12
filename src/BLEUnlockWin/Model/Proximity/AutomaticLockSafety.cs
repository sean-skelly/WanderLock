namespace BLEUnlockWin.Model.Proximity;

/// <summary>
/// Decides whether the PC may be locked automatically, combining every monitored device's evidence.
/// Ported from the macOS app's <c>AutomaticLockSafety</c>.
/// </summary>
public static class AutomaticLockSafety
{
    /// <summary>
    /// The reason to lock now, or null to stay unlocked.
    /// </summary>
    /// <param name="evidence">Evidence for each monitored device. No devices never locks.</param>
    /// <param name="requireAllAway">True: every device must be away or lost ("all away"). False: any one is enough ("any away").</param>
    /// <param name="now">Current monotonic time.</param>
    /// <param name="idle">Time since the last keyboard or mouse input.</param>
    /// <param name="awayDelay">How long a device must measure weak before it counts as away (Delay to Lock).</param>
    /// <param name="signalTimeout">How long without a valid sample before a device counts as lost (No-Signal Timeout).</param>
    /// <param name="lockOnSignalLoss">False treats a lost signal as unknown rather than departure (macOS "Do Not Lock"):
    /// some phones stop advertising while asleep.</param>
    /// <param name="protectWhileActive">Prevent locking while the PC is in use: require idle of at least the away delay
    /// (or, for a lost signal, the longer of the two timeouts).</param>
    public static ProximityLockReason? Reason(
        IReadOnlyCollection<ProximityEvidence> evidence,
        bool requireAllAway,
        TimeSpan now,
        TimeSpan idle,
        TimeSpan awayDelay,
        TimeSpan signalTimeout,
        bool lockOnSignalLoss = true,
        bool protectWhileActive = false)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (evidence.Count == 0)
            return null;

        var eligible = evidence
            .Select(e => e.LockReason(now, awayDelay, signalTimeout))
            .Select(reason => reason == ProximityLockReason.Lost && !lockOnSignalLoss ? null : reason)
            .ToList();

        if (requireAllAway && eligible.Any(r => r == null))
            return null;

        var confirmed = eligible.OfType<ProximityLockReason>().ToList();
        if (confirmed.Count == 0)
            return null;

        // All away: any lost device makes the departure "lost". Any away: a measured departure wins.
        var reason = requireAllAway
            ? (confirmed.Contains(ProximityLockReason.Lost) ? ProximityLockReason.Lost : ProximityLockReason.Away)
            : (confirmed.Contains(ProximityLockReason.Away) ? ProximityLockReason.Away : ProximityLockReason.Lost);

        if (protectWhileActive)
        {
            var idleRequired = reason == ProximityLockReason.Lost
                ? (signalTimeout > awayDelay ? signalTimeout : awayDelay)
                : awayDelay;
            if (idle < idleRequired)
                return null;
        }

        return reason;
    }
}
