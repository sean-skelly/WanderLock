namespace WanderLock.Test.Proximity;

/// <summary>
/// The When Away choices (Lock the PC, Turn Off the Display), which work together or alone, and When Back's Wake the
/// Display for a PC that was never locked.
/// </summary>
public class WhenAwayTests
{
    private static readonly Guid Phone = Guid.NewGuid();

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly RecordingWorkstation _workstation = new();
    private readonly List<AwayOutcome> _outcomes = [];
    private ProximityMonitor _monitor = null!;
    private ProximityAutomationEngine _engine = null!;

    private static Settings Choices(bool locks, bool turnsOffDisplay, bool wakes = false) => new()
    {
        AwayAfter = 2000,
        LockWhenAway = locks,
        TurnOffDisplayWhenAway = turnsOffDisplay,
        WakeDisplayWhenBack = wakes,
    };

    private void Create(Settings settings)
    {
        var reactions = new Mock<IAutomationReaction>();
        reactions.Setup(r => r.AutomaticallyLocked(It.IsAny<AwayAction>())).Callback((AwayAction locked) => _outcomes.Add(locked.Outcome));
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            _workstation, settings, reactions.Object);
        _monitor.SetMonitoredDevices([Phone]);
    }

    private void Samples(int rssi, int seconds)
    {
        for (var t = 0; t < seconds; t++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Phone, rssi);
            _engine.Tick();
        }
    }

    [Theory]
    [InlineData(true, false, AwayOutcome.SessionLocked, "lock")]
    [InlineData(true, true, AwayOutcome.SessionLocked, "lock", "off")] // locked first: a dark, open PC would look locked
    [InlineData(false, true, AwayOutcome.DisplayOff, "off")]
    public void WalkingAway_DoesWhatIsTicked(bool locks, bool turnsOffDisplay, AwayOutcome outcome, params string[] actions) // LOCK-1, LOCK-17
    {
        Create(Choices(locks, turnsOffDisplay));

        Samples(-90, 10);

        Assert.Equal(actions, _workstation.Actions);
        Assert.Equal([outcome], _outcomes);
    }

    [Fact]
    public void WithNothingTicked_NothingHappens() // LOCK-1, LOCK-17
    {
        Create(Choices(locks: false, turnsOffDisplay: false));

        Samples(-90, 90);

        Assert.Empty(_workstation.Actions);
        Assert.Empty(_outcomes);
    }

    [Fact]
    public void ALockWindowsRefuses_LeavesTheDisplayOn_AndIsTriedAgain() // LOCK-14, LOCK-18
    {
        _workstation.LockWorks = false;
        Create(Choices(locks: true, turnsOffDisplay: true));

        Samples(-90, 10);

        Assert.All(_workstation.Actions, action => Assert.Equal("lock", action)); // a dark screen would look locked
        Assert.True(_workstation.Actions.Count > 1);
        Assert.Empty(_outcomes);
    }

    [Theory]
    [InlineData(true, "off", "wake")]
    [InlineData(false, "off")] // Wake the Display isn't ticked
    public void ComingBackToAnUnlockedPC_WakesTheDisplay_OnlyIfTicked(bool wakes, params string[] actions) // LOCK-19
    {
        Create(Choices(locks: false, turnsOffDisplay: true, wakes));
        Samples(-90, 10);

        Samples(-55, 6);

        Assert.Equal(actions, _workstation.Actions);
    }

    [Fact]
    public void ChangingTheChoices_ReachesTheEngine()
    {
        Create(Choices(locks: true, turnsOffDisplay: false));

        _engine.Configure(Choices(locks: false, turnsOffDisplay: true));
        Samples(-90, 10);

        Assert.Equal(["off"], _workstation.Actions);
    }

    [Fact]
    public void TickingLock_WhileTheDeviceIsAway_LocksAPCWithOnlyItsDisplayOff() // LOCK-20
    {
        Create(Choices(locks: false, turnsOffDisplay: true));
        Samples(-90, 10);

        _engine.Configure(Choices(locks: true, turnsOffDisplay: true));
        Samples(-90, 3);

        Assert.Equal(["off", "lock", "off"], _workstation.Actions);
    }

    [Fact]
    public void TickingTurnOffTheDisplay_WhileTheDeviceIsAway_DoesNotLockAgain() // LOCK-13
    {
        // Someone signed in again without the phone, and is choosing in the menu.
        Create(Choices(locks: true, turnsOffDisplay: false));
        Samples(-90, 10);

        _engine.Configure(Choices(locks: true, turnsOffDisplay: true));
        Samples(-90, 10);

        Assert.Equal(["lock"], _workstation.Actions);
    }

    [Fact]
    public void OnlyTheDryRunWorkstation_IsSimulated()
    {
        Assert.True(new DryRunWorkstation().IsSimulated);
        Assert.False(((IWorkstation)_workstation).IsSimulated);
    }
}
