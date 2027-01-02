namespace WanderLock.Test.Services;

/// <summary>
/// The host drives a real advertisement source and suspends monitoring while Bluetooth is unavailable.
/// </summary>
public sealed class ProximityAutomationHostBluetoothTests : IDisposable
{
    private const ulong PhoneAddress = 0x001122334455;

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly Mock<ISystemPowerEvents> _power = new();
    private readonly Mock<ILog> _log = new();
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationHost _host;
    private readonly RecordingWorkstation _workstation = new();
    private readonly Mock<ILog> _signals = new();
    private Action _suspending = () => { };
    private Action _resumed = () => { };

    public ProximityAutomationHostBluetoothTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => _now);
        var settings = new Settings { AwayAfter = 5_000 };
        _monitor = new ProximityMonitor(() => _now, settings);
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings, AutomationReactions.None);
        _power.Setup(p => p.Listen(It.IsAny<Action>(), It.IsAny<Action>()))
            .Callback((Action s, Action r) => (_suspending, _resumed) = (s, r))
            .Returns(Mock.Of<IDisposable>());
        _host = new ProximityAutomationHost(_ble, _monitor, engine, new SignalLog(_signals.Object, _monitor, new DeviceNumbers(), () => 0), _power.Object, _log.Object);
    }

    public void Dispose()
    {
        _host.Dispose();
        _ble.Dispose();
    }

    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

    [Fact]
    public void TheReadings_ReachTheSignalLog()
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();

        Advertise(-50, seconds: 11);

        _signals.Verify(l => l.Write(LogDetail.Detailed, "Signal: device 1 -50 dBm (present), 11 readings of -50, longest gap 1 s"), Times.Once);
    }

    [Fact]
    public void TimeAsleep_IsNotAGapInTheSignal()
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();
        Advertise(-50, seconds: 5);

        _suspending(); // no tick until it wakes up
        _now += TimeSpan.FromHours(8);
        _resumed();
        Advertise(-50, seconds: 11);

        _signals.Verify(l => l.Write(LogDetail.Detailed, "Signal: device 1 -50 dBm (present), 11 readings of -50, longest gap 1 s"), Times.Once);
        _signals.Verify(l => l.Write(LogDetail.Detailed, It.IsAny<string>()), Times.Once);
    }

    /// <summary>One advertisement and one host tick per second.</summary>
    private void Advertise(int rssi, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _source.Advertise(PhoneAddress, rssi);
            _host.Tick();
        }
    }

    private void Wait(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _host.Tick();
        }
    }

    [Fact]
    public void Start_StartsWatching()
    {
        _host.Start();

        Assert.Equal(1, _source.StartCount);
    }

    [Fact]
    public void RealAdvertisements_DriveTheEngine() // LOCK-1
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();

        Advertise(-55, 3);
        Advertise(-90, 10); // the median turns weak on the 3rd far reading, then Away After (5 s)

        Assert.Equal(["lock"], _workstation.Actions);
    }

    [Fact]
    public void BluetoothFailure_SuspendsMonitoring_AndNothingLocks() // LOCK-22
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();
        Advertise(-55, 3);

        _source.Fail("RadioNotAvailable");
        Assert.True(_monitor.IsSuspended);

        Wait(4); // before the retry interval: still off
        Assert.True(_monitor.IsSuspended);
        Assert.Empty(_workstation.Actions);
    }

    [Fact]
    public void BluetoothRecovery_ResumesMonitoring_ViaTheTickRetry() // LOCK-24
    {
        _host.Start();
        _source.Fail("RadioNotAvailable");

        Wait((int)BleService.RetryInterval.TotalSeconds);

        Assert.Equal(2, _source.StartCount);
        Assert.False(_monitor.IsSuspended);
    }

    [Theory]
    [InlineData(-90, 6)]
    [InlineData(null, 60)]
    public void LeavingWhileBluetoothIsOff_LocksOnceItWorksAgain(int? rssi, int seconds) // LOCK-23, LOCK-24
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();
        Advertise(-55, 3);
        _source.Fail("RadioNotAvailable");
        Wait((int)BleService.RetryInterval.TotalSeconds);
        Assert.False(_monitor.IsSuspended);

        Hear(rssi, seconds - 1);
        Assert.Empty(_workstation.Actions);

        Hear(rssi, 1);
        Assert.Equal(["lock"], _workstation.Actions);
    }

    private void Hear(int? rssi, int seconds)
    {
        if (rssi is { } heard)
            Advertise(heard, seconds);
        else
            Wait(seconds);
    }

    [Fact]
    public void Start_WhenBluetoothCannotStart_Suspends() // LOCK-22
    {
        _source.StartException = new InvalidOperationException("no radio");

        _host.Start();

        Assert.True(_monitor.IsSuspended);
    }

    [Fact]
    public void SleepAndBluetoothProblems_AreLogged()
    {
        _host.Start();

        _suspending();
        _resumed();
        _source.Fail("RadioNotAvailable");
        Wait(60); // retried, and works again

        var lines = _log.Invocations.Select(i => (string)i.Arguments[1]!).ToList();
        Assert.Equal(["The PC goes to sleep", "The PC woke up"], lines.Take(2));
        Assert.StartsWith("Bluetooth doesn't work: ", lines[2]);
        Assert.Contains("RadioNotAvailable", lines[2]);
        Assert.Equal(["Bluetooth works again"], lines.Skip(3));
    }

    private List<string> Lines => [.. _log.Invocations.Select(i => (string)i.Arguments[1]!)];

    [Fact]
    public void APauseThatNobodyAnnounced_IsLogged()
    {
        _host.Start();
        Wait(3);

        _now += TimeSpan.FromSeconds(40);
        _host.Tick();
        Wait(3);

        Assert.Equal(["The app stood still for 40 s: it hung, or the PC slept without announcing it"], Lines);
    }

    [Fact]
    public void AShortPause_IsNotLogged()
    {
        _host.Start();
        Wait(3);

        _now += ProximityAutomationHost.LongestPause;
        _host.Tick();

        Assert.Empty(Lines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the timer runs before the news of the wake arrives
    public void AnAnnouncedSleep_IsNotAPause(bool ticksFirst)
    {
        _host.Start();
        Wait(3);

        _suspending();
        _now += TimeSpan.FromHours(8);
        if (ticksFirst)
            _host.Tick();
        _resumed();
        Wait(3);

        Assert.Equal(["The PC goes to sleep", "The PC woke up"], Lines);
    }

    [Fact]
    public void BluetoothBackWhileAsleep_StaysSuspendedUntilWake() // LOCK-22
    {
        _host.Start();
        _suspending();
        _source.Fail("RadioNotAvailable");

        Wait((int)BleService.RetryInterval.TotalSeconds); // Bluetooth comes back
        Assert.True(_ble.IsBluetoothAvailable);
        Assert.True(_monitor.IsSuspended);

        _resumed();
        Assert.False(_monitor.IsSuspended);
    }

    [Fact]
    public void WakeWhileBluetoothOff_StaysSuspended() // LOCK-22
    {
        _host.Start();
        _suspending();
        _source.Fail("RadioNotAvailable");

        _resumed();

        Assert.True(_monitor.IsSuspended);
    }

    [Fact]
    public void Dispose_StopsFollowingBluetoothAvailability()
    {
        _host.Start();
        _host.Dispose();

        _source.Fail("RadioNotAvailable");

        Assert.False(_monitor.IsSuspended);
    }
}
