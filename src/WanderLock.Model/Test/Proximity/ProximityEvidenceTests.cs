namespace WanderLock.Test.Proximity;

/// <summary>
/// Port of the macOS app's proximity and activity-safety checks (BLEUnlockMac/Tests/main.swift).
/// Each scenario keeps the original order of observations and the original check messages.
/// Times are seconds of monotonic uptime.
/// </summary>
public class ProximityEvidenceTests
{
    private const int UnlockRssi = -67;
    private const int LockRssi = -85;

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static void Observe(ProximityEvidence evidence, int rssi, double time) =>
        evidence.Observe(rssi, S(time), UnlockRssi, LockRssi);

    private static void ObserveRange(ProximityEvidence evidence, int rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
            Observe(evidence, rssi, t);
    }

    /// <summary>
    /// The Mac tests' lock(): 10 s away delay, 120 s signal timeout, signal-loss locking off, activity protection on.
    /// </summary>
    private static AwayReason Lock(ProximityEvidence[] evidence, double at, double idle, bool all = true) =>
        AutomaticLockSafety.Reason(evidence, requireAllAway: all, now: S(at), idle: S(idle),
            awayDelay: S(10), signalTimeout: S(120), lockOnSignalLoss: false, protectWhileActive: true);

    private static ProximityEvidence DeskPhoneThenExpired()
    {
        var desk = new ProximityEvidence();
        ObserveRange(desk, -64, 0, 5);
        desk.ExpireSignal();
        return desk;
    }

    private static ProximityEvidence Distant()
    {
        var distant = new ProximityEvidence();
        ObserveRange(distant, -92, 115, 126);
        return distant;
    }

    [Fact]
    public void PhoneSleepingOnDesk_DoesNotLockAnActiveWorker() // LOCK-4, LOCK-8
    {
        var desk = new ProximityEvidence();
        ObserveRange(desk, -64, 0, 5);

        Assert.True(desk.IsStablyClose(S(5)), "Sustained nearby phone must qualify for unlock");
        Assert.True(Lock([desk], 15, 15) == AwayReason.None, "Ten seconds of silence must not lock");
        Assert.True(Lock([desk], 124, 124) == AwayReason.None, "Brief phone sleep is not departure");
        Assert.True(Lock([desk], 126, 1) == AwayReason.None, "Typing must suppress even a prolonged dropout");
        Assert.True(Lock([desk], 126, 120) == AwayReason.None, "Phone screen-off silence must not lock even while the PC is idle");

        desk.ExpireSignal();

        Assert.True(Lock([desk], 126, 120) == AwayReason.None, "Signal-expiry cleanup must not turn phone sleep into departure");
        Assert.False(desk.IsStablyClose(S(126)), "Expired data must never unlock");
        foreach (var time in new[] { 300.0, 1800.0, 86400.0 })
            Assert.True(Lock([desk], time, time) == AwayReason.None, "Phone silence must never impose a PC lock deadline");
    }

    [Fact]
    public void InvalidReadingsDuringPhoneSleep_DoNotLock() // LOCK-4
    {
        var sleeping = new ProximityEvidence();
        ObserveRange(sleeping, -64, 0, 5);
        for (var t = 6; t <= 140; t++)
            sleeping.Observe(0, S(t), UnlockRssi, LockRssi);

        Assert.True(Lock([sleeping], 140, 140) == AwayReason.None, "Invalid readings during phone sleep must not lock");

        Observe(sleeping, -64, 150);

        Assert.True(Lock([sleeping], 150, 150) == AwayReason.None, "A nearby wakeup must remain unlocked");
        Assert.False(sleeping.IsStablyClose(S(150)), "A wakeup still needs fresh unlock confirmation");
    }

    [Fact]
    public void RealDeparture_NeedsFullDelayOfWeakSignal_AndIdle() // LOCK-2, LOCK-8
    {
        var away = new ProximityEvidence();
        ObserveRange(away, -92, 0, 9);

        Assert.True(Lock([away], 9, 30) == AwayReason.None, "Weak signal must persist for the full delay");

        Observe(away, -92, 10);

        Assert.True(Lock([away], 10, 10) == AwayReason.Away, "Confirmed distance should lock after ten seconds");
        Assert.True(Lock([away], 10, 0) == AwayReason.None, "Working at the PC must suppress distance-based locking");

        Observe(away, -60, 11);
        Assert.False(away.IsStablyClose(S(11)), "A strong outlier must not unlock");

        // Recovery into the hysteresis band cancels locking without authorizing unlocking.
        ObserveRange(away, -76, 12, 17);
        Assert.True(Lock([away], 17, 30) == AwayReason.None, "Recovered signal must cancel pending lock");
        Assert.False(away.IsStablyClose(S(17)), "Intermediate RSSI must not authorize unlocking");
    }

    [Fact]
    public void WeakObservationFollowedBySilence_DoesNotCompleteDistanceTimer() // LOCK-3
    {
        var weakThenSilent = new ProximityEvidence();
        ObserveRange(weakThenSilent, -92, 0, 3);

        Assert.False(weakThenSilent.IsWeak(S(10), S(10)), "Stale weak evidence must cancel the distance timer");
        Assert.True(Lock([weakThenSilent], 10, 30) == AwayReason.None, "Silence must not be interpreted as continued distance");
    }

    [Fact]
    public void Outliers_StaleAndInvalidData() // LOCK-7
    {
        var nearby = new ProximityEvidence();
        ObserveRange(nearby, -64, 0, 5);
        Observe(nearby, -105, 6);

        Assert.Equal(-64, nearby.FilteredRssi); // Median filtering must reject an isolated weak spike
        Assert.True(Lock([nearby], 6, 60) == AwayReason.None, "Isolated attenuation must not lock");
        Assert.True(nearby.IsStablyClose(S(6)), "One weak outlier must not cancel confirmed proximity");

        ObserveRange(nearby, -64, 7, 10);
        Assert.True(nearby.IsStablyClose(S(10)), "Stable recovery must restore unlock eligibility");

        // No cached or invalid data may authorize a new unlock or manufacture a distant phone.
        Assert.False(nearby.IsStablyClose(S(16)), "Cached proximity must expire");
        Observe(nearby, -64, 17);
        Assert.False(nearby.IsStablyClose(S(17)), "A gap must restart close confirmation");
        ObserveRange(nearby, -64, 18, 20);
        Assert.True(nearby.IsStablyClose(S(20)), "Fresh close samples must confirm proximity again");

        var timestamp = nearby.LastSampleAt;
        foreach (var rssi in new[] { 0, 1, 127, -127 })
            Assert.False(nearby.Observe(rssi, S(21), UnlockRssi, LockRssi), "Invalid RSSI must be rejected");
        Assert.True(nearby.LastSampleAt == timestamp, "Invalid samples must not refresh the last valid time");
        Assert.False(nearby.IsStablyClose(S(26)), "Delayed unlock must fail after evidence goes stale");

        Assert.True(Lock([new ProximityEvidence()], 500, 500) == AwayReason.None, "Never-seen devices must not manufacture absence");
        Assert.True(Lock([], 500, 500) == AwayReason.None, "No selected device must not lock");
    }

    [Fact]
    public void MultipleDevices_KeepAnyAndAllDepartureSemantics() // LOCK-6
    {
        var desk = DeskPhoneThenExpired();
        var distant = new ProximityEvidence();
        var close = new ProximityEvidence();
        for (var t = 115; t <= 126; t++)
        {
            Observe(distant, -92, t);
            Observe(close, -64, t);
        }

        Assert.True(Lock([distant, close], 126, 20) == AwayReason.None, "All-away mode must retain a nearby device");
        Assert.True(Lock([distant, close], 126, 20, all: false) == AwayReason.Away, "Any-away mode must retain its semantics");
        Assert.True(Lock([distant, desk], 126, 20) == AwayReason.None, "All-away mode needs measured distance for every monitored device");
        Assert.True(Lock([distant, desk], 126, 120) == AwayReason.None, "A silent device must not count as confirmed departure in all-away mode");
        Assert.True(Lock([distant, desk], 126, 20, all: false) == AwayReason.Away, "Measured departure is sufficient in any-away mode");
    }

    [Fact]
    public void ReturningToDesk_QualifiesQuickly_WithoutAcceptingASpike()
    {
        var arrival = new ProximityEvidence();
        Observe(arrival, -64, 0);
        Assert.False(arrival.IsStablyClose(S(0)), "One nearby sample must not unlock");
        Observe(arrival, -64, 0.3);
        Assert.False(arrival.IsStablyClose(S(0.3)), "A short advertising burst must not unlock");
        Observe(arrival, -64, 0.6);
        Assert.True(arrival.IsStablyClose(S(0.6)), "A nearby phone must qualify after 0.6 seconds");

        var spike = new ProximityEvidence();
        Observe(spike, -60, 0);
        Observe(spike, -90, 0.7);
        Assert.False(spike.IsStablyClose(S(0.7)), "One high sample followed by a weak sample must not unlock");

        var sparseArrival = new ProximityEvidence();
        Observe(sparseArrival, -64, 0);
        Observe(sparseArrival, -64, 1);
        Assert.True(sparseArrival.IsStablyClose(S(1)), "Two spaced close samples must suffice");

        int[] fluctuating = [-68, -69, -68, -72, -69, -68, -72, -69];
        for (var i = 0; i < fluctuating.Length; i++)
        {
            arrival.Observe(fluctuating[i], S(i + 1), unlockRssi: -70, lockRssi: -85);
            Assert.True(arrival.IsStablyClose(S(i + 1)), "Small fluctuations around the tuned threshold must not starve unlock");
        }

        ObserveRange(arrival, -78, 10, 14);
        Assert.False(arrival.IsStablyClose(S(14)), "Sustained movement beyond the unlock threshold must cancel eligibility");
    }

    [Theory]
    [InlineData(29, 30, AwayReason.None)]
    [InlineData(30, 30, AwayReason.Away)]
    [InlineData(9, 5, AwayReason.None)] // never less than the away delay, here 10 s
    [InlineData(10, 5, AwayReason.Away)]
    public void AWeakSignal_LocksOnceThePcIsUnused_ForTheInUseTime(int idle, int inUseFor, AwayReason expected) => // LOCK-8
        Assert.Equal(expected, AutomaticLockSafety.Reason([Distant()], true, S(126), S(idle), S(10), S(120),
            protectWhileActive: true, inUseFor: S(inUseFor)));

    [Theory]
    [InlineData(299, 300, AwayReason.None)]
    [InlineData(300, 300, AwayReason.Lost)]
    [InlineData(119, 30, AwayReason.None)] // never less than the signal timeout, here 120 s
    [InlineData(120, 30, AwayReason.Lost)]
    public void ALostSignal_LocksOnceThePcIsUnused_ForTheInUseTime(int idle, int inUseFor, AwayReason expected) => // LOCK-8
        Assert.Equal(expected, AutomaticLockSafety.Reason([DeskPhoneThenExpired()], true, S(126), S(idle), S(10), S(120),
            protectWhileActive: true, inUseFor: S(inUseFor)));

    [Fact]
    public void TheInUseTime_DoesNotMatter_WithoutTheProtection() => // LOCK-8
        Assert.Equal(AwayReason.Away, AutomaticLockSafety.Reason([Distant()], true, S(126), S(0), S(10), S(120), inUseFor: S(300)));

    [Fact]
    public void DefaultPolicy_KeepsSignalLossLocking_AndActivityProtectionIsOptIn() // LOCK-4, LOCK-5, LOCK-6, LOCK-8
    {
        var desk = DeskPhoneThenExpired();
        var distant = Distant();

        Assert.True(AutomaticLockSafety.Reason([desk], true, S(126), S(0), S(10), S(120)) == AwayReason.Lost,
            "Default policy must preserve existing signal-loss locking");
        Assert.True(AutomaticLockSafety.Reason([desk], true, S(126), S(0), S(10), S(120), protectWhileActive: true) == AwayReason.None,
            "Activity protection must be opt-in");
        Assert.True(AutomaticLockSafety.Reason([desk], true, S(126), S(120), S(10), S(120), protectWhileActive: true) == AwayReason.Lost,
            "Activity protection must eventually allow default loss locking");
        Assert.True(AutomaticLockSafety.Reason([distant], true, S(126), S(0), S(10), S(120)) == AwayReason.Away,
            "Default measured-distance locking must not require keyboard idle");
        Assert.True(AutomaticLockSafety.Reason([distant, desk], true, S(126), S(0), S(10), S(120)) == AwayReason.Lost,
            "Default all-away policy must retain lost devices as departure evidence");

        var neverSeen = new ProximityEvidence(startedAt: S(0));
        Assert.False(neverSeen.IsStablyClose(S(120)), "Startup state must never authorize an unlock");
        Assert.True(AutomaticLockSafety.Reason([neverSeen], true, S(120), S(0), S(10), S(120)) == AwayReason.Lost,
            "Default timeout must still apply to a monitored device never seen after startup");
        Assert.True(AutomaticLockSafety.Reason([neverSeen], true, S(120), S(120), S(10), S(120), lockOnSignalLoss: false) == AwayReason.None,
            "Opting out of signal-loss locking must also cover startup timeouts");
    }

    [Fact]
    public void AnyAway_WithNoDeviceAwayOrLost_DoesNotLock() // LOCK-6
    {
        var close = new ProximityEvidence();
        ObserveRange(close, -64, 0, 5);

        Assert.Equal(AwayReason.None, Lock([close, close], 5, 60, all: false));
    }

    [Fact]
    public void Reason_RejectsNullEvidence()
    {
        Assert.Throws<ArgumentNullException>(() => AutomaticLockSafety.Reason(null!, true, S(0), S(0), S(10), S(120)));
    }
}
