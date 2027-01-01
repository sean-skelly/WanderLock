namespace WanderLock.Test.Proximity;

/// <summary>
/// Tests for the per-device presence tracking ported from the macOS app's BLE.swift
/// (startMonitor, updateMonitoredState, the proximity and signal timers, and updateAggregatePresence).
/// </summary>
public class ProximityMonitorTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Watch = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly Settings _settings = new() { AwayAfter = 10_000, SignalTimeout = 60_000 }; // unlock −60, lock −80
    private readonly List<PresenceUpdate> _updates = [];
    private readonly ProximityMonitor _monitor;

    public ProximityMonitorTests()
    {
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.Listen(_updates.Add);
    }

    private void At(double secondsFromStart) => _now = TimeSpan.FromSeconds(1000 + secondsFromStart);

    /// <summary>Send one sample per second for each second in [from, to], ticking first like the engine does.</summary>
    private void Samples(Guid device, int rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            _monitor.OnSample(device, rssi);
        }
    }

    private void TickAt(double secondsFromStart)
    {
        At(secondsFromStart);
        _monitor.Tick();
    }

    // ----- Monitored set -----

    [Fact]
    public void NoMonitoredDevices_IsNeitherPresentNorLocking() // LOCK-7
    {
        Assert.False(_monitor.Presence);
        Assert.False(_monitor.IsAway);
        Assert.Equal(AwayReason.None, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    [Fact]
    public void NewlyMonitoredDevice_StartsPresent()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Assert.True(_monitor.Presence);
        Assert.False(_monitor.IsAway);
        Assert.Equal([Phone], _monitor.MonitoredDevices);
    }

    [Fact]
    public void SamplesForUnmonitoredDevices_AreIgnored()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Watch, -50, 0, 3);

        Assert.Null(_monitor.BestRssi);
        Assert.Empty(_updates);
    }

    [Fact]
    public void AddingADevice_KeepsExistingDevicesEvidence()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -50, 0, 2);

        _monitor.SetMonitoredDevices([Phone, Watch]);

        Assert.True(_monitor.HasStableUnlockEvidence());
        Assert.Equal(-50, _monitor.BestRssi);
    }

    [Fact]
    public void RemovingADevice_RecomputesAndNotifies()
    {
        _monitor.Configure(new Settings { AwayAfter = 10_000, AwayDeviceRule = AwayDeviceRule.AllAway });
        _monitor.SetMonitoredDevices([Phone, Watch]);
        Samples(Phone, -90, 0, 10);
        TickAt(10);
        Assert.False(_monitor.IsAway); // the watch is still present
        _updates.Clear();

        _monitor.SetMonitoredDevices([Phone]);

        Assert.True(_monitor.IsAway);
        _ = Assert.Single(_updates);
    }

    // ----- Close -----

    [Fact]
    public void StablyCloseSamples_RestorePresence_AfterDeviceWasLost() // LOCK-5
    {
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(60); // never seen → lost
        Assert.False(_monitor.Presence);
        _updates.Clear();

        Samples(Phone, -55, 61, 62);

        Assert.True(_monitor.Presence);
        var update = Assert.Single(_updates);
        Assert.True(update.IsBack);
        Assert.Equal(Phone, update.Device);
    }

    [Fact]
    public void CloseForLongEnough_CountsAsPresent_WithoutWaitingForAnotherSample()
    {
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(60); // never seen → lost
        _updates.Clear();
        foreach (var t in new[] { 61, 61.3 })
        {
            At(t);
            _monitor.OnSample(Phone, -55);
        }
        Assert.False(_monitor.Presence); // two samples, but not yet for StableCloseDuration

        TickAt(62);

        Assert.True(_monitor.HasStableUnlockEvidence());
        Assert.True(_monitor.Presence);
        Assert.False(_monitor.IsAway);
        Assert.Equal([new PresenceUpdate(IsBack: true, IsAway: false, Phone, -55)], _updates);
    }

    [Fact]
    public void CloseSamplesFollowedBySilence_DoNotCountAsPresent()
    {
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(60);
        _updates.Clear();
        foreach (var t in new[] { 61, 61.3 })
        {
            At(t);
            _monitor.OnSample(Phone, -55);
        }

        TickAt(67); // longer than MaximumSampleGap

        Assert.True(_monitor.IsAway);
        Assert.Empty(_updates);
    }

    [Fact]
    public void FreshCloseEvidence_NotifiesEvenWhenAlreadyPresent()
    {
        // macOS: close evidence after a display wake or short dropout re-runs the unlock path.
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -55, 0, 1);

        var update = Assert.Single(_updates);
        Assert.True(update.IsBack);
        Assert.False(update.IsAway);
        Assert.True(update.FreshCloseEvidenceOnly); // the rules' outcome is unchanged
    }

    [Fact]
    public void AChangeOfTheRulesOutcome_IsNotMarkedAsFreshCloseEvidenceOnly()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 10); // away

        Samples(Phone, -55, 11, 16); // back

        Assert.Equal(2, _updates.Count);
        Assert.All(_updates, u => Assert.False(u.FreshCloseEvidenceOnly));
    }

    [Fact]
    public void ContinuedCloseSamples_DoNotRepeatNotification()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -55, 0, 5);

        Assert.Single(_updates);
    }

    // ----- Away -----

    [Fact]
    public void WeakSignalForAwayAfter_MarksDeviceAway() // LOCK-2
    {
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -90, 0, 9);
        TickAt(9.5);
        Assert.True(_monitor.Presence, "Weak signal must persist for the full delay");

        Samples(Phone, -90, 10, 10);

        Assert.False(_monitor.Presence);
        Assert.True(_monitor.IsAway);
        var update = Assert.Single(_updates);
        Assert.Equal(Phone, update.Device);
        Assert.Equal(-90, update.Rssi);
    }

    [Fact]
    public void RecoveryAboveLockThreshold_CancelsAway() // LOCK-2
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 4);

        Samples(Phone, -70, 5, 9); // hysteresis band: not close, not weak
        TickAt(10);
        Samples(Phone, -90, 11, 12);
        TickAt(13);

        Assert.True(_monitor.Presence);
        Assert.Empty(_updates);
    }

    [Fact]
    public void WeakSampleFollowedBySilence_IsNotAway() // LOCK-3
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 3);

        TickAt(10); // the away deadline passes, but the evidence is stale

        Assert.True(_monitor.Presence, "Silence must not be interpreted as continued distance");
        Assert.Empty(_updates);
    }

    [Fact]
    public void SilenceBetweenWeakSamples_CountsTowardsTheDelay() // LOCK-3
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 3);
        TickAt(10); // stale: silence alone proves nothing
        Assert.True(_monitor.Presence);

        Samples(Phone, -90, 11, 11); // still weak after the silence: it was away all along

        Assert.False(_monitor.Presence);
        Assert.True(_monitor.IsAway);
        Assert.Equal(AwayReason.Away, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    [Fact]
    public void SparseWeakSamples_AreAway_OnlyAfterTheWholeDelay() // LOCK-2, LOCK-3
    {
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -90, 0, 0);
        Samples(Phone, -90, 8, 8);
        Assert.True(_monitor.Presence);

        Samples(Phone, -90, 16, 16);
        Assert.False(_monitor.Presence);
    }

    [Fact]
    public void AStrongerSampleAmongSparseWeakOnes_RestartsTheDelay() // LOCK-2
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 0);
        Samples(Phone, -70, 8, 8); // not close, not weak
        Samples(Phone, -90, 16, 16);
        Samples(Phone, -90, 24, 24);
        Assert.True(_monitor.Presence);

        Samples(Phone, -90, 32, 32);
        Assert.False(_monitor.Presence);
    }

    [Fact]
    public void SilenceOfTheWholeSignalTimeout_IsNotCountedAsWeak() // LOCK-3, LOCK-4
    {
        // With Do Not Lock on signal loss, silence that long is unknown: weak samples before it don't count after it.
        _settings.LockOnSignalLoss = false;
        _monitor.Configure(_settings);
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 0);
        TickAt(60);

        Samples(Phone, -90, 70, 70);

        Assert.Equal(AwayReason.None, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    [Fact]
    public void SparseCloseSamples_AreNotStableCloseEvidence()
    {
        // Only distance may be concluded across a gap: unlocking still needs fresh samples close together.
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -50, 0, 0);
        Samples(Phone, -50, 8, 8);

        Assert.False(_monitor.HasStableUnlockEvidence());
    }

    // ----- Lost -----

    [Fact]
    public void NoValidSamplesForSignalTimeout_MarksDeviceLost() // LOCK-4
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -70, 0, 1);

        TickAt(60.5);
        Assert.True(_monitor.Presence);

        TickAt(61);

        Assert.False(_monitor.Presence);
        Assert.True(_monitor.IsAway);
        Assert.Null(_monitor.BestRssi);
        var update = Assert.Single(_updates);
        Assert.Equal(-70, update.Rssi);
    }

    [Fact]
    public void InvalidSamples_DoNotKeepTheSignalAlive() // LOCK-4
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -70, 0, 0);

        for (var t = 1; t <= 60; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -127);
        }

        Assert.False(_monitor.Presence);
    }

    [Fact]
    public void SignalLoss_FiresOnce()
    {
        _monitor.SetMonitoredDevices([Phone]);

        TickAt(60);
        TickAt(120);
        TickAt(500);

        Assert.Single(_updates);
    }

    [Fact]
    public void LostDevice_StillYieldsLostLockReason() // LOCK-4
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -70, 0, 0);
        TickAt(60);

        Assert.Equal(AwayReason.Lost, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void AnAwayDevice_ThatFallsSilent_IsReportedOnce_AndBecomesLost() // LOCK-4
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 10); // away after the 10 s delay
        Assert.Single(_updates);
        Assert.Equal(AwayReason.Away, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));

        TickAt(71); // then nothing for the 60 s signal timeout

        Assert.Single(_updates); // still away: nothing new to report
        Assert.True(_monitor.IsAway);
        Assert.Null(_monitor.BestRssi);
        Assert.Equal(AwayReason.Lost, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void LockOnSignalLossOff_LostDeviceDoesNotYieldLockReason() // LOCK-4, LOCK-5
    {
        _monitor.Configure(new Settings { SignalTimeout = 60_000, LockOnSignalLoss = false });
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(60);

        Assert.Equal(AwayReason.None, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    // ----- Multiple devices -----

    [Fact]
    public void AllAway_RequiresEveryDeviceAway() // LOCK-6
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }

        Assert.True(_monitor.Presence);
        Assert.False(_monitor.IsAway);
        Assert.Equal(AwayReason.None, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void AnyAway_LocksWhenOneDeviceIsAway() // LOCK-6
    {
        _monitor.Configure(new Settings { AwayAfter = 10_000, AwayDeviceRule = AwayDeviceRule.AnyAway });
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }

        Assert.True(_monitor.Presence); // any close
        Assert.True(_monitor.IsAway);
        Assert.Equal(AwayReason.Away, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void AllClose_RequiresEveryDevicePresent()
    {
        _monitor.Configure(new Settings { AwayAfter = 10_000, BackDeviceRule = BackDeviceRule.AllClose });
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }

        Assert.False(_monitor.Presence);
        Assert.False(_monitor.IsAway); // all away is still the lock rule
        Assert.False(_monitor.HasStableUnlockEvidence());
    }

    [Fact]
    public void HasStableUnlockEvidence_AnyClose()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);

        Samples(Phone, -55, 0, 1);

        Assert.True(_monitor.HasStableUnlockEvidence());
    }

    [Fact]
    public void HasStableUnlockEvidence_FalseWithoutDevices()
    {
        Assert.False(_monitor.HasStableUnlockEvidence());
    }

    // ----- Devices that may unlock (DECISIONS.md 16: a device followed by name may only lock) -----

    [Fact]
    public void MayUnlock_CountsOnlyTheDevicesThatMayUnlock()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);

        Samples(Phone, -55, 0, 1); // only the phone, which may only lock, is close

        Assert.True(_monitor.HasStableUnlockEvidence()); // the engine still counts it, to wake a display it turned off
        Assert.True(_monitor.MayUnlock(_ => true));
        Assert.False(_monitor.MayUnlock(device => device == Watch));
    }

    [Fact]
    public void MayUnlock_WithAllClose_NeedsOnlyTheDevicesThatMayUnlockToBeClose()
    {
        _settings.BackDeviceRule = BackDeviceRule.AllClose;
        _monitor.Configure(_settings);
        _monitor.SetMonitoredDevices([Phone, Watch]);

        Samples(Watch, -55, 0, 1); // the phone, which may only lock, gives no close evidence

        Assert.False(_monitor.MayUnlock(_ => true));
        Assert.True(_monitor.MayUnlock(device => device == Watch));
    }

    [Fact]
    public void MayUnlock_IsFalse_WhenNoDeviceMayUnlock()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -55, 0, 1);

        Assert.False(_monitor.MayUnlock(_ => false));
    }

    [Fact]
    public void StrongestUnlockingDevice_IsTheStrongestStablyCloseDeviceThatMayUnlock()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 1; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -50);
            _monitor.OnSample(Watch, -58);
        }

        Assert.Equal<(Guid, int)?>((Phone, -50), _monitor.StrongestUnlockingDevice(_ => true));
        Assert.Equal<(Guid, int)?>((Watch, -58), _monitor.StrongestUnlockingDevice(device => device == Watch));
        Assert.Null(_monitor.StrongestUnlockingDevice(_ => false));
    }

    [Fact]
    public void BestRssi_IsStrongestFilteredReading()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);
        At(0);
        _monitor.OnSample(Phone, -75);
        _monitor.OnSample(Watch, -65);

        Assert.Equal(-65, _monitor.BestRssi);
    }

    // ----- Settings -----

    [Fact]
    public void ChangingDeviceRule_RecomputesAndNotifies()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }
        _updates.Clear();

        _monitor.Configure(new Settings { AwayAfter = 10_000, AwayDeviceRule = AwayDeviceRule.AnyAway });

        Assert.True(_monitor.IsAway);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsEditedAfterwards_DontReachTheMonitor(bool configured)
    {
        if (configured)
            _monitor.Configure(_settings);
        _monitor.SetMonitoredDevices([Phone]);

        _settings.AwayRssiThreshold = -95; // the phone, at -90, would no longer count as weak
        Samples(Phone, -90, 0, 10);

        Assert.True(_monitor.IsAway);
    }

    [Fact]
    public void SilentFor_IsTheTimeSinceTheLastSample_AlsoAfterTheSignalTimeout()
    {
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(4);
        Assert.Equal(TimeSpan.FromSeconds(4), _monitor.SilentFor(Phone)); // never heard: since monitoring started

        Samples(Phone, -50, 5, 7);
        Assert.Equal(TimeSpan.Zero, _monitor.SilentFor(Phone));

        TickAt(70);
        Assert.True(_monitor.IsAway);
        Assert.Equal(TimeSpan.FromSeconds(63), _monitor.SilentFor(Phone));
    }

    [Fact]
    public void SilentFor_IsUnknown_WhileSuspended_AndForOtherDevices_AndThenCountsFromTheResume()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -50, 0, 2);

        _monitor.Suspend();
        TickAt(100);
        Assert.Null(_monitor.SilentFor(Phone));

        _monitor.Resume();
        TickAt(104);
        Assert.Equal(TimeSpan.FromSeconds(4), _monitor.SilentFor(Phone));
        Assert.Null(_monitor.SilentFor(Watch));
    }

    [Fact]
    public void Configure_RejectsInvalidSettings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _monitor.Configure(new Settings { SignalTimeout = 0 }));
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new ProximityMonitor(null!, new Settings()));
        Assert.Throws<ArgumentNullException>(() => new ProximityMonitor(() => TimeSpan.Zero, null!));
    }
}
