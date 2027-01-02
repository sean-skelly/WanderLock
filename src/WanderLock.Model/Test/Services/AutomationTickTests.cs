namespace WanderLock.Test.Services;

/// <summary>
/// What happens once a second (<see cref="AutomationTick"/>): in which order, and that a step that fails doesn't keep the
/// PC from locking.
/// </summary>
public sealed class AutomationTickTests : IDisposable
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private static readonly string[] AllSteps = ["bluetooth", "lock", "signal log", "identify log", "unlock", "status", "icon"];

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly List<string> _steps = []; // in the order they ran; some do their part more than once a second
    private readonly List<string> _errors = [];
    private string _failing = ""; // the step that throws
    private readonly Settings _settings = new() { SignalTimeout = 60_000 };
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ProximityAutomationHost _host;
    private readonly IdentifyLog _identifyLog;
    private readonly ProximityUnlocker _unlocker;
    private readonly AutomationTick _tick;

    public AutomationTickTests()
    {
        var source = new Mock<IAdvertisementSource>();
        source.Setup(s => s.Listen(It.IsAny<Action<BleAdvertisement>>(), It.IsAny<Action<string>>())).Returns(Mock.Of<IDisposable>());
        source.Setup(s => s.Tick()).Callback(() => Ran("bluetooth"));
        _ble = new BleService(source.Object, NoLog.Instance, () => _now);
        _ble.SetMonitoredDevices([Phone]);

        var workstation = new Mock<IWorkstation>();
        // Refused, so that it is tried every second, and the unlocker has no lock to react to before its turn.
        workstation.Setup(w => w.Lock()).Returns(false).Callback(() => Ran("lock"));
        var idle = Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1));
        _monitor = new ProximityMonitor(() => _now, _settings);
        _engine = new ProximityAutomationEngine(_monitor, idle, workstation.Object, _settings, AutomationReactions.None);

        var signal = new Mock<ILog>();
        signal.Setup(l => l.Write(LogDetail.Normal, It.Is<string>(line => line.Contains("counts as away")))).Callback(() => Ran("signal log"));
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(LogDetail.Normal, It.IsAny<string>())).Callback((LogDetail _, string line) => _errors.Add(line));
        var power = Mock.Of<ISystemPowerEvents>(p => p.Listen(It.IsAny<Action>(), It.IsAny<Action>()) == Mock.Of<IDisposable>());
        _host = new ProximityAutomationHost(_ble, _monitor, _engine, new SignalLog(signal.Object, _monitor, new DeviceNumbers(), () => 0),
            power, log.Object);

        _identifyLog = new IdentifyLog(NoLog.Instance, new NearbyIdentifier(_ble), () =>
        {
            Ran("identify log");
            return _settings;
        }, () => _now);
        var session = Mock.Of<ISessionEvents>(s => s.Listen(It.IsAny<Action>(), It.IsAny<Action>()) == Mock.Of<IDisposable>());
        var display = Mock.Of<IDisplayEvents>(d => d.Listen(It.IsAny<Action>()) == Mock.Of<IDisposable>());
        _unlocker = new ProximityUnlocker(_monitor, _engine, workstation.Object, session, display, idle,
            Mock.Of<IUnlockRequester>(), Mock.Of<IUnlockSupport>(), Mock.Of<IPasswordStore>(), () =>
            {
                Ran("unlock");
                return _now;
            }, () => _settings, AutomationReactions.None);
        _tick = new AutomationTick(_host, _identifyLog, _unlocker, () => Ran("status"), () => Ran("icon"), log.Object);
        _host.Start();
        _steps.Clear();
    }

    public void Dispose()
    {
        _host.Dispose();
        _unlocker.Dispose();
        _engine.Dispose();
        _ble.Dispose();
    }

    private void Ran(string step)
    {
        _steps.Add(step);
        if (step == _failing)
            throw new InvalidOperationException($"{step} doesn't work");
    }

    private void RunSeconds(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _tick.Tick();
        }
    }

    /// <summary>Until the second in which the phone counts as lost.</summary>
    private void UntilThePhoneIsLost()
    {
        RunSeconds(59);
        Assert.DoesNotContain("lock", _steps);
        _steps.Clear();
        RunSeconds(1);
    }

    [Fact]
    public void TheSteps_RunInThisOrder()
    {
        UntilThePhoneIsLost();

        Assert.Equal(AllSteps, _steps.Distinct());
        Assert.Empty(_errors);
    }

    [Theory]
    [InlineData("bluetooth")]
    [InlineData("signal log")]
    [InlineData("identify log")]
    [InlineData("unlock")]
    [InlineData("status")]
    [InlineData("icon")]
    public void AStepThatFails_DoesNotStopTheLocking_OrTheOthers_AndIsLoggedOnce(string failing) // LOCK-30
    {
        _failing = failing;

        UntilThePhoneIsLost();

        Assert.Equal(AllSteps, _steps.Distinct());
        Assert.Contains($"{failing} doesn't work", Assert.Single(_errors));
    }

    [Fact]
    public void AnErrorInTheLocking_DoesNotStopTheOthers_AndItTriesAgain()
    {
        _failing = "lock";

        UntilThePhoneIsLost();
        Assert.Equal(AllSteps, _steps.Distinct());
        _failing = "";
        _steps.Clear();
        RunSeconds(1);

        Assert.Contains("lock", _steps);
        Assert.Contains("lock doesn't work", Assert.Single(_errors));
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        static void nothing() { }
        Assert.Throws<ArgumentNullException>(() => new AutomationTick(null!, _identifyLog, _unlocker, nothing, nothing, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new AutomationTick(_host, null!, _unlocker, nothing, nothing, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new AutomationTick(_host, _identifyLog, null!, nothing, nothing, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new AutomationTick(_host, _identifyLog, _unlocker, null!, nothing, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new AutomationTick(_host, _identifyLog, _unlocker, nothing, null!, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new AutomationTick(_host, _identifyLog, _unlocker, nothing, nothing, null!));
    }
}
