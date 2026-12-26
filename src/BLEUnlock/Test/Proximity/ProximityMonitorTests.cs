namespace BLEUnlock.Test.Proximity;

/// <summary>
/// Tests for the per-device presence tracking ported from the macOS app's BLE.swift
/// (startMonitor, updateMonitoredState, the proximity and signal timers, and updateAggregatePresence).
/// </summary>
public class ProximityMonitorTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Watch = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly Settings _settings = new() { DelayToLock = 10_000, SignalTimeout = 60_000 }; // unlock −60, lock −80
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
    public void NoMonitoredDevices_IsNeitherPresentNorLocking()
    {
        Assert.False(_monitor.Presence);
        Assert.False(_monitor.ShouldLock);
        Assert.Equal(ProximityLockReason.None, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    [Fact]
    public void NewlyMonitoredDevice_StartsPresent()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Assert.True(_monitor.Presence);
        Assert.False(_monitor.ShouldLock);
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
        _monitor.Configure(new Settings { DelayToLock = 10_000, LockDeviceLogic = LockDeviceLogic.AllAway });
        _monitor.SetMonitoredDevices([Phone, Watch]);
        Samples(Phone, -90, 0, 10);
        TickAt(10);
        Assert.False(_monitor.ShouldLock); // the watch is still present
        _updates.Clear();

        _monitor.SetMonitoredDevices([Phone]);

        Assert.True(_monitor.ShouldLock);
        _ = Assert.Single(_updates);
    }

    // ----- Close -----

    [Fact]
    public void StablyCloseSamples_RestorePresence_AfterDeviceWasLost()
    {
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(60); // never seen → lost
        Assert.False(_monitor.Presence);
        _updates.Clear();

        Samples(Phone, -55, 61, 62);

        Assert.True(_monitor.Presence);
        var update = Assert.Single(_updates);
        Assert.True(update.ShouldUnlock);
        Assert.Equal(Phone, update.Device);
    }

    [Fact]
    public void FreshCloseEvidence_NotifiesEvenWhenAlreadyPresent()
    {
        // macOS: close evidence after a display wake or short dropout re-runs the unlock path.
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -55, 0, 1);

        var update = Assert.Single(_updates);
        Assert.True(update.ShouldUnlock);
        Assert.False(update.ShouldLock);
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
    public void WeakSignalForDelayToLock_MarksDeviceAway()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Samples(Phone, -90, 0, 9);
        TickAt(9.5);
        Assert.True(_monitor.Presence, "Weak signal must persist for the full delay");

        Samples(Phone, -90, 10, 10);

        Assert.False(_monitor.Presence);
        Assert.True(_monitor.ShouldLock);
        var update = Assert.Single(_updates);
        Assert.Equal(Phone, update.Device);
        Assert.Equal(-90, update.Rssi);
    }

    [Fact]
    public void RecoveryAboveLockThreshold_CancelsAway()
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
    public void WeakSampleFollowedBySilence_IsNotAway()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 3);

        TickAt(10); // the away deadline passes, but the evidence is stale

        Assert.True(_monitor.Presence, "Silence must not be interpreted as continued distance");
        Assert.Empty(_updates);
    }

    [Fact]
    public void AwayDeadline_RestartsWithNextWeakSample()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 3);
        TickAt(10); // stale: nothing happens

        Samples(Phone, -90, 11, 21);

        Assert.False(_monitor.Presence);
    }

    // ----- Lost -----

    [Fact]
    public void NoValidSamplesForSignalTimeout_MarksDeviceLost()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -70, 0, 1);

        TickAt(60.5);
        Assert.True(_monitor.Presence);

        TickAt(61);

        Assert.False(_monitor.Presence);
        Assert.True(_monitor.ShouldLock);
        Assert.Null(_monitor.BestRssi);
        var update = Assert.Single(_updates);
        Assert.Equal(-70, update.Rssi);
    }

    [Fact]
    public void InvalidSamples_DoNotKeepTheSignalAlive()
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
    public void LostDevice_StillYieldsLostLockReason()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -70, 0, 0);
        TickAt(60);

        Assert.Equal(ProximityLockReason.Lost, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void AnAwayDevice_ThatFallsSilent_IsReportedOnce_AndBecomesLost()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Samples(Phone, -90, 0, 10); // away after the 10 s delay
        Assert.Single(_updates);
        Assert.Equal(ProximityLockReason.Away, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));

        TickAt(71); // then nothing for the 60 s signal timeout

        Assert.Single(_updates); // still away: nothing new to report
        Assert.True(_monitor.ShouldLock);
        Assert.Null(_monitor.BestRssi);
        Assert.Equal(ProximityLockReason.Lost, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void LockOnSignalLossOff_LostDeviceDoesNotYieldLockReason()
    {
        _monitor.Configure(new Settings { SignalTimeout = 60_000, LockOnSignalLoss = false });
        _monitor.SetMonitoredDevices([Phone]);
        TickAt(60);

        Assert.Equal(ProximityLockReason.None, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    // ----- Multiple devices -----

    [Fact]
    public void AllAway_RequiresEveryDeviceAway()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }

        Assert.True(_monitor.Presence);
        Assert.False(_monitor.ShouldLock);
        Assert.Equal(ProximityLockReason.None, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void AnyAway_LocksWhenOneDeviceIsAway()
    {
        _monitor.Configure(new Settings { DelayToLock = 10_000, LockDeviceLogic = LockDeviceLogic.AnyAway });
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }

        Assert.True(_monitor.Presence); // any close
        Assert.True(_monitor.ShouldLock);
        Assert.Equal(ProximityLockReason.Away, _monitor.AutomaticLockReason(TimeSpan.Zero, protectWhileActive: false));
    }

    [Fact]
    public void AllClose_RequiresEveryDevicePresent()
    {
        _monitor.Configure(new Settings { DelayToLock = 10_000, UnlockDeviceLogic = UnlockDeviceLogic.AllClose });
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }

        Assert.False(_monitor.Presence);
        Assert.False(_monitor.ShouldLock); // all away is still the lock rule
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

    // ----- Devices that may unlock (PLAN §6 decision 16: a device followed by name may only lock) -----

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
        _settings.UnlockDeviceLogic = UnlockDeviceLogic.AllClose;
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
    public void HasFreshWeakEvidence_TracksCurrentWeakSamples()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Assert.False(_monitor.HasFreshWeakEvidence());

        Samples(Phone, -90, 0, 0);
        Assert.True(_monitor.HasFreshWeakEvidence());

        At(6);
        Assert.False(_monitor.HasFreshWeakEvidence());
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
    public void ChangingDeviceLogic_RecomputesAndNotifies()
    {
        _monitor.SetMonitoredDevices([Phone, Watch]);
        for (var t = 0; t <= 10; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(Watch, -55);
        }
        _updates.Clear();

        _monitor.Configure(new Settings { DelayToLock = 10_000, LockDeviceLogic = LockDeviceLogic.AnyAway });

        Assert.True(_monitor.ShouldLock);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsEditedAfterwards_DontReachTheMonitor(bool configured)
    {
        if (configured)
            _monitor.Configure(_settings);
        _monitor.SetMonitoredDevices([Phone]);

        _settings.LockRssiThreshold = -95; // the phone, at -90, would no longer count as weak
        Samples(Phone, -90, 0, 10);

        Assert.True(_monitor.ShouldLock);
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
