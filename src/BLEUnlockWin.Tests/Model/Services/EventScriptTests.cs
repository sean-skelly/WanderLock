using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// The user's event script (macOS "Run script on lock/unlock", AppDelegate.runScript), here a PowerShell
/// script (PLAN §6 decision 2) at a fixed per-user path, with the macOS event names and argument order.
/// </summary>
public class EventScriptTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly Mock<IProcessLauncher> _launcher = new();
    private readonly Mock<IUnlockEvents> _unlock = new();
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly BleService _ble = new(TimeSpan.Zero); // simulated devices
    private readonly Settings _settings = new() { DelayToLock = 2000, SignalTimeout = 30_000 };
    private readonly ProximityMonitor _monitor;
    private ProximityAutomationEngine _engine = null!;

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

    private Guid Tag => _ble.CreateDeviceGuid("12:34:56:78:9A:BC");

    private string ScriptPath => Path.Combine(_dir, "event.ps1");

    private EventScript Create(bool isDryRun = false)
    {
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun), _settings);
        return new EventScript(_engine, _monitor, _ble, _launcher.Object, ScriptPath, _unlock.Object);
    }

    private void WalkAway()
    {
        for (var t = 0; t <= 10; t++)
        {
            _now = TimeSpan.FromSeconds(1000 + t);
            _monitor.OnSample(Tag, -90);
        }
    }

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
        Assert.Equal(["intruded"], EventScript.BuildArguments("intruded", null, null, null, null));
    }

    // ----- Running -----

    [Fact]
    public void DefaultPath_IsInTheAppDataFolder()
    {
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "event.ps1"),
            EventScript.DefaultPath);
    }

    [Fact]
    public void Run_StartsPowerShellHidden_WithTheScriptAndArguments()
    {
        File.WriteAllText(ScriptPath, "# test");
        using var script = Create();

        script.Run("intruded");

        var call = Assert.Single(_launcher.Invocations);
        // The full path: a powershell.exe next to the app or in the current folder must never run instead.
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), call.Arguments[0]);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden",
            "-File", ScriptPath, "intruded"], Assert.IsAssignableFrom<IReadOnlyList<string>>(call.Arguments[1]));
    }

    [Fact]
    public void Run_WithoutAScript_DoesNothing()
    {
        using var script = Create();

        script.Run("intruded");

        Assert.Empty(_launcher.Invocations);
    }

    [Fact]
    public void AutomaticLock_RunsAway_WithTheTriggeringDevice()
    {
        File.WriteAllText(ScriptPath, "# test");
        using var script = Create();

        WalkAway();

        var args = Assert.IsAssignableFrom<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1]);
        Assert.Equal(["away", "-90", "Simulated Tag", "12:34:56:78:9A:BC", "-90"], args.Skip(8));
    }

    [Fact]
    public void DryRun_DoesNotRunTheScript()
    {
        File.WriteAllText(ScriptPath, "# test");
        using var script = Create(isDryRun: true);

        WalkAway();

        Assert.Empty(_launcher.Invocations);
    }

    [Fact]
    public void LauncherFailure_IsSwallowed()
    {
        File.WriteAllText(ScriptPath, "# test");
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), Mock.Of<IWorkstation>(), _settings);
        var throwing = new Mock<IProcessLauncher>();
        throwing.Setup(l => l.Start(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()))
            .Throws(new System.ComponentModel.Win32Exception("not found"));
        using var script = new EventScript(_engine, _monitor, _ble, throwing.Object, ScriptPath);

        script.Run("intruded"); // must not throw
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
        using var script = Create();

        _unlock.Raise(u => u.Unlocked += null, _unlock.Object, new UnlockRequestEventArgs(Tag, -55, IsSimulated: false));

        var args = Assert.IsAssignableFrom<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1]);
        Assert.Equal("unlocked", args[8]);
        Assert.Contains("-55", args);
    }

    [Fact]
    public void Intruded_RunsTheIntrudedEvent()
    {
        File.WriteAllText(ScriptPath, "# test");
        using var script = Create();

        _unlock.Raise(u => u.Intruded += null, _unlock.Object, EventArgs.Empty);

        var args = Assert.IsAssignableFrom<IReadOnlyList<string>>(Assert.Single(_launcher.Invocations).Arguments[1]);
        Assert.Equal("intruded", args[8]);
    }

    [Fact]
    public void Dispose_StopsListeningToUnlocks()
    {
        File.WriteAllText(ScriptPath, "# test");
        var script = Create();
        script.Dispose();

        _unlock.Raise(u => u.Intruded += null, _unlock.Object, EventArgs.Empty);

        Assert.Empty(_launcher.Invocations);
    }
}
