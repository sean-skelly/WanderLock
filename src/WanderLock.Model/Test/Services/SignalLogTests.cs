namespace WanderLock.Test.Services;

/// <summary>
/// The log lines about the monitored devices' signal: each change between present and away, and with Detailed the
/// smoothed signal every ten seconds.
/// </summary>
public class SignalLogTests
{
    private static readonly Guid Phone = Guid.NewGuid();

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private int _others = 3; // devices heard beside the monitored ones
    private readonly ProximityMonitor _monitor;
    private readonly SignalLog _signal;
    private readonly List<string> _normal = [];
    private readonly List<string> _detailed = [];

    public SignalLogTests()
    {
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(It.IsAny<LogDetail>(), It.IsAny<string>()))
            .Callback((LogDetail detail, string message) => (detail == LogDetail.Normal ? _normal : _detailed).Add(message));
        _monitor = new ProximityMonitor(() => _now, new Settings { AwayAfter = 5000, SignalTimeout = 60_000 });
        _signal = new SignalLog(log.Object, _monitor, new DeviceNumbers(), () => _others);
    }

    /// <summary>One second after the other, as the app's timer does.</summary>
    private void Run(int seconds, int? rssi)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            if (rssi is { } heard)
                Hear(heard);
            _monitor.Tick();
            _signal.Tick();
        }
    }

    private void Hear(int rssi)
    {
        if (_monitor.OnSample(Phone, rssi))
            _signal.OnSample(new RssiSample(Phone, rssi));
    }

    [Fact]
    public void EachChange_IsWrittenOnce()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Run(8, rssi: -50);
        Run(20, rssi: -90);
        Run(10, rssi: -50);

        Assert.Equal(["device 1 counts as present, -50 dBm", "device 1 counts as away, -90 dBm", "device 1 counts as present, -50 dBm"],
            _normal.Where(line => line.Contains("counts as")));
    }

    [Fact]
    public void OneOfSeveralDevicesAway_SaysThatItIsNotEnoughToLock()
    {
        var watch = Guid.NewGuid();
        _monitor.SetMonitoredDevices([Phone, watch]);
        Run(3, rssi: -50);

        for (var i = 0; i < 20; i++)
        {
            _monitor.OnSample(watch, -50);
            Run(1, rssi: -90);
        }

        Assert.False(_monitor.IsAway);
        Assert.Equal(["device 1 counts as away, -90 dBm", "Not enough to lock with this device rule: another device doesn't count as away"], _normal[^3..^1]);
    }

    [Fact]
    public void ALostDevice_HasNoSignal()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(5, rssi: -50);

        Run(61, rssi: null);

        Assert.Equal("device 1 counts as away, no signal; 3 other devices heard in the last 30 s", _normal[^2]);
    }

    [Theory]
    [InlineData(0, "; no other device heard in the last 30 s")] // Bluetooth went deaf
    [InlineData(1, "; 1 other device heard in the last 30 s")]
    public void ALostDevice_SaysWhetherOthersAreStillHeard(int others, string expected)
    {
        _others = others;
        _monitor.SetMonitoredDevices([Phone]);

        Run(61, rssi: null);

        Assert.Contains(_normal, line => line.EndsWith(expected));
    }

    private const string Before = "Signal before, every 10 s: ";

    private List<string> Traces => [.. _normal.Where(line => line.StartsWith(Before))];

    private static readonly AwayAction Locked = new(AwayReason.Away, AwayOutcome.SessionLocked, Phone, -90);

    [Fact]
    public void ALock_ShowsTheLastTwoMinutes_AFadingSignal()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(100, rssi: -50);
        foreach (var rssi in new[] { -56, -62, -68, -74, -79 })
            Run(10, rssi);

        _signal.AutomaticallyLocked(Locked);

        Assert.Equal([Before + "device 1 -50, -50, -50, -50, -50, -50, -50, -56, -62, -68, -74, -79 dBm"], Traces);
    }

    [Fact]
    public void ASignalThatDropsOut_ShowsTheSilence()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(120, rssi: -50);

        Run(61, rssi: null);

        Assert.Equal([Before + "device 1 -50, -50, -50, -50, -50, -50, none, none, none, none, none, none dBm"], Traces);
    }

    [Fact]
    public void AReturn_ShowsWhatCameBeforeIt()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(61, rssi: null);
        Run(20, rssi: null);

        Run(3, rssi: -50);

        Assert.Equal(2, Traces.Count);
        Assert.EndsWith("none, none, -50 dBm", Traces[1]);
    }

    [Fact]
    public void WhatWasBeforeTheStart_IsNotCalledSilence()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(25, rssi: -50);

        _signal.SessionLocked(byApp: false, userHadLeft: false);

        Assert.Equal([Before + "device 1 -50, -50, -50 dBm"], Traces);
    }

    [Fact]
    public void AfterASuspension_TheSignalBeforeStartsAgain()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(60, rssi: -50);
        _monitor.Suspend();
        _signal.Suspend();
        Run(60, rssi: null);
        _monitor.Resume();
        Run(15, rssi: -60);

        _signal.AutomaticallyLocked(Locked);

        Assert.Equal(Before + "device 1 -60, -60 dBm", Traces[^1]);
    }

    [Fact]
    public void ALockAndTheChangeBehindIt_ShareOneLine()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(30, rssi: -50);
        Run(6, rssi: -90);

        _signal.AutomaticallyLocked(Locked);
        Run(2, rssi: -90);
        _signal.SessionLocked(byApp: true, userHadLeft: false);
        Run(2, rssi: -90);

        Assert.Single(Traces);
    }

    [Fact]
    public void SeveralDevices_AreTracedTogether()
    {
        var watch = Guid.NewGuid();
        _monitor.SetMonitoredDevices([Phone, watch]);
        Run(10, rssi: -50);

        _signal.UserReturned(new PresenceUpdate(true, false, Phone, -50), Locked, wokeDisplay: false);

        Assert.Equal([Before + "device 1 -50 dBm; device 2 none"], Traces);
    }

    [Fact]
    public void WithNothingMonitored_ThereIsNoSignalBefore()
    {
        Run(10, rssi: -50);

        _signal.SessionLocked(byApp: false, userHadLeft: false);

        Assert.Empty(_normal);
    }

    [Fact]
    public void TheSignal_IsWrittenEveryTenSeconds_ForDetailedOnly()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Run(31, rssi: -50);

        Assert.Equal([
            "Signal: device 1 -50 dBm (present), 11 readings of -50, longest gap 1 s",
            "Signal: device 1 -50 dBm (present), 10 readings of -50, longest gap 1 s",
            "Signal: device 1 -50 dBm (present), 10 readings of -50, longest gap 1 s"], _detailed);
    }

    [Fact]
    public void APatchySignal_ShowsItsRangeAndItsGap() // why a PC wasn't locked although its phone was far away
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(11, rssi: -84);

        Run(2, rssi: null);
        Run(1, rssi: -81);
        Run(6, rssi: null);
        Run(1, rssi: -88);

        Assert.EndsWith(", 2 readings from -81 to -88, longest gap 7 s", _detailed[^1]);
    }

    [Fact]
    public void ASilentDevice_ShowsForHowLong_AndTheGapThatEnds()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(11, rssi: -50);

        Run(24, rssi: null);
        Run(6, rssi: -52);

        Assert.Equal([
            "Signal: device 1 -50 dBm (present), no readings for 10 s",
            "Signal: device 1 -50 dBm (present), no readings for 20 s",
            "Signal: device 1 -52 dBm (present), 6 readings of -52, longest gap 25 s"], _detailed[1..]);
    }

    [Fact]
    public void ADeviceNotHeardYet_HasNoReadings()
    {
        _monitor.SetMonitoredDevices([Phone]);

        Run(11, rssi: null);

        Assert.Equal(["Signal: device 1 no signal (present), no readings yet"], _detailed);
    }

    [Fact]
    public void OneReading_IsSingular()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(10, rssi: null);

        Run(1, rssi: -50);

        Assert.Contains(", 1 reading of -50, ", Assert.Single(_detailed));
    }

    [Fact]
    public void SeveralDevices_ShareALine_EachWithItsOwnReadings()
    {
        var watch = Guid.NewGuid();
        _monitor.SetMonitoredDevices([Phone, watch]);
        Run(10, rssi: -50);
        _monitor.OnSample(watch, -60);
        _signal.OnSample(new RssiSample(watch, -60));

        Run(1, rssi: -50);

        Assert.Equal(["Signal: device 1 -50 dBm (present), 11 readings of -50, longest gap 1 s; device 2 -60 dBm (present), 1 reading of -60, longest gap 1 s"],
            _detailed);
    }

    [Fact]
    public void WithNothingMonitored_NothingIsWritten()
    {
        Run(30, rssi: -50);

        Assert.Empty(_normal);
        Assert.Empty(_detailed);
    }

    [Fact]
    public void ADeviceAddedAgain_IsReportedAgain()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(2, rssi: -50);
        _monitor.SetMonitoredDevices([]);
        Run(2, rssi: null);
        _monitor.SetMonitoredDevices([Phone]);
        Run(10, rssi: -50);

        Assert.Equal(2, _normal.Count);
        Assert.EndsWith(", 7 readings of -50, longest gap 1 s", Assert.Single(_detailed)); // what came before is forgotten
    }

    [Fact]
    public void WhileSuspended_NothingIsWritten_AndThenItsPresenceIsUnknown()
    {
        _monitor.SetMonitoredDevices([Phone]);
        Run(2, rssi: -50);
        _monitor.Suspend();
        _signal.Suspend();
        Run(30, rssi: null);
        Assert.Single(_normal);

        _monitor.Resume();
        Run(1, rssi: null);

        Assert.Equal("device 1 not seen again yet, no signal", _normal[^1]);
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        Assert.Throws<ArgumentNullException>(() => new SignalLog(null!, _monitor, new DeviceNumbers(), () => 0));
        Assert.Throws<ArgumentNullException>(() => new SignalLog(NoLog.Instance, null!, new DeviceNumbers(), () => 0));
        Assert.Throws<ArgumentNullException>(() => new SignalLog(NoLog.Instance, _monitor, null!, () => 0));
        Assert.Throws<ArgumentNullException>(() => new SignalLog(NoLog.Instance, _monitor, new DeviceNumbers(), null!));
    }
}
