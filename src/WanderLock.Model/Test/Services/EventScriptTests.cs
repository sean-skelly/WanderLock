using System.Globalization;

namespace WanderLock.Test.Services;

/// <summary>
/// The user's event script (macOS "Run script on lock/unlock", AppDelegate.runScript), run as the
/// system needs it (<see cref="EventScriptCommand"/>), with the macOS argument order and event names, but for
/// <c>unlocked-manually</c> (macOS "intruded").
/// </summary>
public sealed class EventScriptTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WanderLockTests", Guid.NewGuid().ToString("N"));
    private readonly Mock<IProcessLauncher> _launcher = new();
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance); // simulated devices
    private readonly Settings _settings = new() { AwayAfter = 2000, SignalTimeout = 30_000 };
    private readonly ProximityMonitor _monitor;

    public EventScriptTests()
    {
        Directory.CreateDirectory(_dir);
        _ble.StartWatching(); // the simulated devices are heard once scanning starts, as in the app
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.SetMonitoredDevices([Tag]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static readonly Guid Tag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    private string ScriptPath => Path.Combine(_dir, "event-actions.ps1");

    /// <summary>A command with two arguments of its own, before the event's.</summary>
    private EventScriptCommand Command => new(ScriptPath, "script-host", ["-File", ScriptPath]);

    /// <summary>The script, with an engine that reports its locks to it.</summary>
    private EventScript Create(bool isDryRun = false, bool isLocked = false)
    {
        var script = new EventScript(_monitor, _ble, _launcher.Object, Command, NoLog.Instance);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun && w.IsLocked == isLocked && w.Lock()), _settings, script);
        return script;
    }

    private ProximityAutomationEngine _engine = null!;

    private void Samples(int rssi, int seconds)
    {
        for (var t = 0; t < seconds; t++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Tag, rssi);
        }
    }

    private void WalkAway() => Samples(-90, 11);

    private void ComeBack() => Samples(-55, 5);

    /// <summary>The events the script ran for, in order.</summary>
    private IEnumerable<string> Events => _launcher.Invocations.Select(i => ((IReadOnlyList<string>)i.Arguments[1]!)[2]);

    // ----- Arguments, as documented in the macOS README -----

    [Fact]
    public void Arguments_WithDevice()
    {
        Assert.Equal(["away", "-72", "Phone", "AA:BB:CC:DD:EE:FF", "-90"],
            EventScript.BuildArguments("away", -72, "Phone", "AA:BB:CC:DD:EE:FF", -90));
    }

    [Fact]
    public void Arguments_DeviceWithoutAggregateRssi_KeepsPositions()
    {
        Assert.Equal(["lost", "", "Phone", "AA:BB:CC:DD:EE:FF", ""],
            EventScript.BuildArguments("lost", null, "Phone", "AA:BB:CC:DD:EE:FF", null));
    }

    [Fact]
    public void Arguments_WithoutDevice()
    {
        Assert.Equal(["unlocked", "-60"], EventScript.BuildArguments("unlocked", -60, null, null, null));
        Assert.Equal(["unlocked-manually"], EventScript.BuildArguments("unlocked-manually", null, null, null, null));
    }

    /// <summary>
    /// Swedish, for one, writes -72 with a minus sign that isn't a hyphen, which a script can't read as a number.
    /// </summary>
    [Fact]
    public void Arguments_AreTheSameInEveryLanguage()
    {
        var before = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "\u2212";
        CultureInfo.CurrentCulture = culture;
        try
        {
            Assert.Equal("\u221272", $"{-72}"); // or this test proves nothing
            Assert.Equal(["away", "-72", "Phone", "AA:BB:CC:DD:EE:FF", "-90"],
                EventScript.BuildArguments("away", -72, "Phone", "AA:BB:CC:DD:EE:FF", -90));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // ----- Running -----

    [Fact]
    public void Run_StartsTheCommand_WithItsArgumentsBeforeTheEvents()
    {
        File.WriteAllText(ScriptPath, "# test");
        var script = Create();

        script.Run("unlocked-manually");

        var call = Assert.Single(_launcher.Invocations);
        Assert.Equal("script-host", call.Arguments[0]);
        Assert.Equal(["-File", ScriptPath, "unlocked-manually"], actual: Assert.IsType<IReadOnlyList<string>>(call.Arguments[1], exactMatch: false));
    }

    [Fact]
    public void ARun_IsLogged_WithoutTheDevice()
    {
        File.WriteAllText(ScriptPath, "# test");
        var log = new Mock<ILog>();

        new EventScript(_monitor, _ble, _launcher.Object, Command, log.Object).Run("away", Tag, -90);

        log.Verify(l => l.Write(LogDetail.Normal, "Started the event script: away"), Times.Once);
        log.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "The event script ended with error code 1: away")]
    [InlineData(-1073741510, "The event script ended with error code -1073741510: away")]
    public void AScriptThatEndsWithAnError_IsLogged(int exitCode, string? expected)
    {
        File.WriteAllText(ScriptPath, "# test");
        var lines = new List<string>();
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(LogDetail.Normal, It.IsAny<string>())).Callback((LogDetail _, string line) => lines.Add(line));
        new EventScript(_monitor, _ble, _launcher.Object, Command, log.Object).Run("away", Tag, -90);
        var ended = Assert.IsType<Action<int>>(Assert.Single(_launcher.Invocations).Arguments[2]);
        Assert.Equal(["Started the event script: away"], lines); // it doesn't wait

        ended(exitCode);

        Assert.Equal(expected is null ? [] : [expected], lines.Skip(1));
    }

    [Fact]
    public void Run_WithoutAScript_DoesNothing()
    {
        var script = Create();

        script.Run("unlocked-manually");

        Assert.Empty(_launcher.Invocations);
    }

    [Fact]
    public void AutomaticLock_RunsAway_WithTheTriggeringDevice()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create();

        WalkAway();

        var args = Assert.IsType<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1], exactMatch: false);
        Assert.Equal(["away", "-90", "Simulated Tag", "12:34:56:78:9A:BC", "-90"], args.Skip(2));
    }

    [Fact]
    public void ADeviceWithoutANameOrAddress_IsPassedByItsId()
    {
        // As documented for the script: $4 is the address, or the ID.
        File.WriteAllText(ScriptPath, "# test");
        var device = Guid.NewGuid();
        var source = new FakeAdvertisementSource();
        using var ble = new BleService(source, NoLog.Instance);
        ble.StartWatching();
        source.Advertise(BleSender.FromSystemId(device), -90);

        new EventScript(_monitor, ble, _launcher.Object, Command, NoLog.Instance).Run("away", device, -90);

        var args = Assert.IsType<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1], exactMatch: false);
        Assert.Equal(["away", "", $"{device}", $"{device}", "-90"], args.Skip(2));
    }

    [Fact]
    public void ALockAfterTheSignalWasLost_RunsLost_WithTheLastReading()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create();
        _monitor.OnSample(Tag, -70);

        _now += TimeSpan.FromSeconds(31); // no signal for the 30 s timeout
        _monitor.Tick();

        var args = Assert.IsType<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1], exactMatch: false);
        // No current reading for $2; $5 is the device's last one.
        Assert.Equal(["lost", "", "Simulated Tag", "12:34:56:78:9A:BC", "-70"], args.Skip(2));
    }

    [Fact]
    public void TurningOnlyTheDisplayOff_AlsoRunsAway()
    {
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        File.WriteAllText(ScriptPath, "# test");
        Create();

        WalkAway();

        var args = Assert.IsType<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1], exactMatch: false);
        Assert.Equal("away", args.Skip(2).First());
    }

    [Fact]
    public void DryRun_DoesNotRunTheScript()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create(isDryRun: true);

        WalkAway();

        Assert.Empty(_launcher.Invocations);
    }

    // ----- back: the device is close again after away or lost -----

    [Fact]
    public void AReturn_RunsBack_WithTheDeviceThatCameBack()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create();
        WalkAway();

        ComeBack();

        Assert.Equal(["away", "back"], Events);
        var args = (IReadOnlyList<string>)_launcher.Invocations[1].Arguments[1]!;
        Assert.Equal(["back", "-55", "Simulated Tag", "12:34:56:78:9A:BC", "-55"], args.Skip(2));
    }

    [Fact]
    public void AReturnAfterALostSignal_RunsBack()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create();
        _now += TimeSpan.FromSeconds(31); // no signal for the 30 s timeout
        _monitor.Tick();

        ComeBack();

        Assert.Equal(["lost", "back"], Events);
    }

    [Fact]
    public void Back_RunsOnceForEachTimeAway_NotEachTimeTheSignalGoesUpAndDown()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create();
        WalkAway();
        ComeBack();
        for (var i = 0; i < 5; i++)
        {
            Samples(-90, 1); // weak, but not for long enough to count as away
            ComeBack();
        }
        Assert.Equal(["away", "back"], Events);

        WalkAway();
        ComeBack();

        Assert.Equal(["away", "back", "away", "back"], Events);
    }

    [Fact]
    public void AReturn_RunsBack_AlsoIfOnlyTheDisplayWasTurnedOff()
    {
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        File.WriteAllText(ScriptPath, "# test");
        Create();
        WalkAway();

        ComeBack();

        Assert.Equal(["away", "back"], Events);
    }

    [Fact]
    public void AReturn_DoesNotRunBack_IfTheAppDidNotLock()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create(isLocked: true); // Win+L: the script didn't hear about it either
        WalkAway();

        ComeBack();

        Assert.Empty(Events);
    }

    [Fact]
    public void AReturn_AfterSigningInByHand_StillRunsBack()
    {
        File.WriteAllText(ScriptPath, "# test");
        var script = Create();
        WalkAway();
        script.UnlockedManually(); // the phone is still too far away

        ComeBack();

        Assert.Equal(["away", "unlocked-manually", "back"], Events);
    }

    [Fact]
    public void AReturn_AfterSleep_RunsBack()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create();
        WalkAway();
        _engine.Suspend();
        _now += TimeSpan.FromHours(1);
        _engine.Resume();

        ComeBack();

        Assert.Equal(["away", "back"], Events);
    }

    [Fact]
    public void DryRun_DoesNotRunBack()
    {
        File.WriteAllText(ScriptPath, "# test");
        Create(isDryRun: true);
        WalkAway();

        ComeBack();

        Assert.Empty(Events);
    }

    [Fact]
    public void TheEventsAreListed_ForTheGuideAndTheExample()
    {
        Assert.Equal(["away", "lost", "back", "unlocked", "unlocked-manually"], EventScript.Events);
    }

    [Fact]
    public void TheUserGuide_NamesEveryEvent()
    {
        var guide = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "docs", "USER_GUIDE.md"));

        Assert.All(EventScript.Events, name => Assert.Contains($"| `{name}` |", guide));
    }

    [Fact]
    public void ALockReportedAgain_DoesNotRunTheScriptAgain()
    {
        File.WriteAllText(ScriptPath, "# test");
        var script = Create();

        script.AutomaticallyLocked(new AwayAction(AwayReason.Away, AwayOutcome.SessionLocked, Tag, -90, IsRepeat: true));

        Assert.Empty(_launcher.Invocations); // the user left once
    }

    [Fact]
    public void LauncherFailure_IsSwallowed() // LOCK-30
    {
        File.WriteAllText(ScriptPath, "# test");
        var throwing = new Mock<IProcessLauncher>();
        throwing.Setup(l => l.Start(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<Action<int>?>()))
            .Throws(new System.ComponentModel.Win32Exception("not found"));
        var script = new EventScript(_monitor, _ble, throwing.Object, Command, NoLog.Instance);

        script.Run("unlocked-manually"); // must not throw
    }

    // ----- Device address for $4 -----

    [Fact]
    public void GetDeviceAddress_KnownAndUnknown()
    {
        Assert.Equal("12:34:56:78:9A:BC", _ble.GetDeviceAddress(Tag));
        Assert.Null(_ble.GetDeviceAddress(Guid.NewGuid()));
    }

    [Fact]
    public void Unlocked_RunsTheUnlockedEvent_WithTheDevice()
    {
        File.WriteAllText(ScriptPath, "# test");
        var script = Create();

        script.Unlocked(new UnlockRequest(Tag, -55, IsSimulated: false));

        var args = Assert.IsType<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1], exactMatch: false);
        Assert.Equal("unlocked", args[2]);
        Assert.Contains("-55", args);
    }

    [Fact]
    public void UnlockedByHand_RunsTheUnlockedManuallyEvent()
    {
        File.WriteAllText(ScriptPath, "# test");
        var script = Create();

        script.UnlockedManually();

        var args = Assert.IsType<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1], exactMatch: false);
        Assert.Equal("unlocked-manually", args[2]);
    }
}
