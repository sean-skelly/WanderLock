namespace WanderLock.Test.Proximity;

/// <summary>
/// A real walk away from the PC and back with a phone in a pocket (recorded 2026-12-28, DECISIONS.md 21). Far away only an
/// odd advertisement gets through, 5 to 37 s apart: too far apart for the old rule, which started the Away After time
/// again at each gap, and too close together for the No-Signal Timeout. The PC never locked.
/// </summary>
public class RecordedWalkTests
{
    /// <summary>Seconds since the start, and the raw RSSI.</summary>
    private static readonly (double At, int Rssi)[] Walk =
    [
        (0.0, -68), (1.4, -60), (2.8, -61), (4.7, -72), (6.1, -66), (8.0, -67),
        (8.8, -66), (10.8, -65), (11.3, -59), (18.7, -61), (20.1, -57), (22.1, -60),
        (23.4, -62), (28.1, -56), (29.5, -59), (31.4, -56), (32.8, -56), (34.1, -59),
        (35.5, -60), (35.5, -60), (35.5, -59), (37.7, -58), (38.8, -69), (38.8, -69),
        (38.8, -71), (40.2, -69), (45.4, -72), (46.8, -81), (77.1, -81), (83.7, -84),
        (87.8, -86), (97.1, -85), (134.0, -87), (134.6, -89), (148.0, -82), (161.5, -84),
        (174.9, -87), (184.3, -89), (192.3, -85), (197.0, -78), (197.0, -78), (197.0, -77),
        (198.3, -78), (198.3, -78), (198.3, -78), (199.7, -73), (199.7, -73), (199.7, -73),
        (203.0, -72), (204.4, -55), (209.1, -61), (210.4, -65), (213.8, -52), (215.1, -64),
        (216.5, -62), (218.4, -52), (219.8, -55), (221.2, -56), (224.5, -56), (225.9, -56),
        (227.8, -59), (229.2, -56), (231.1, -57), (232.5, -59),
    ];

    [Fact]
    public void TheWalk_LocksOnceWhileAway_AndTheReturnIsNoticed() // LOCK-3, LOCK-13
    {
        var now = TimeSpan.Zero;
        var settings = new Settings { BackRssiThreshold = -65, AwayRssiThreshold = -70, AwayAfter = 15_000, SignalTimeout = 60_000 };
        var monitor = new ProximityMonitor(() => now, settings);
        var idle = new Mock<IIdleTimeSource>();
        idle.Setup(i => i.GetIdleTime()).Returns(TimeSpan.FromHours(1));
        var workstation = new Mock<IWorkstation>();
        workstation.Setup(w => w.Lock()).Returns(true);
        var locks = new List<(double At, AwayReason Reason)>();
        var returns = new List<double>();
        var reactions = new Mock<IAutomationReaction>();
        reactions.Setup(r => r.AutomaticallyLocked(It.IsAny<AwayAction>()))
            .Callback((AwayAction locked) => locks.Add((now.TotalSeconds, locked.Reason)));
        reactions.Setup(r => r.UserReturned(It.IsAny<PresenceUpdate>(), It.IsAny<AwayAction>(), It.IsAny<bool>())).Callback(() => returns.Add(now.TotalSeconds));
        using var engine = new ProximityAutomationEngine(monitor, idle.Object, workstation.Object, settings, reactions.Object);
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);

        var nextTick = 1.0;
        foreach (var (at, rssi) in Walk)
        {
            for (; nextTick <= at; nextTick++)
            {
                now = TimeSpan.FromSeconds(nextTick);
                engine.Tick();
            }
            now = TimeSpan.FromSeconds(at);
            monitor.OnSample(phone, rssi);
        }

        var (lockedAt, reason) = Assert.Single(locks);
        Assert.Equal(AwayReason.Away, reason);
        Assert.InRange(lockedAt, 60, 90);        // it left at about 40 s
        Assert.InRange(Assert.Single(returns), 205, 220); // and was back at about 210 s
        Assert.True(monitor.Presence);
    }
}
