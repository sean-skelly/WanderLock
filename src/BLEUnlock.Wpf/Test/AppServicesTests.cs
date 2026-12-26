namespace BLEUnlock.Wpf.Test;

/// <summary>
/// The app's composition root: every service created once, in a written order, and disposed in reverse.
/// </summary>
public sealed class AppServicesTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;

    public AppServicesTests()
    {
        _services = new AppServices(SettingsPath);
    }

    private string SettingsPath => Path.Combine(_testDir, "settings.json");

    public void Dispose()
    {
        _services.Dispose();
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, recursive: true);
    }

    [Fact]
    public void Settings_UseTheGivenPath()
    {
        _services.Settings.Change(s => s.NotifyOnLock = false);

        Assert.True(File.Exists(SettingsPath));
    }

    [Fact]
    public void TheMenuAndBluetooth_ShareTheSameServices()
    {
        // Simulated devices, so the test doesn't depend on real ones nearby.
        using var services = new AppServices(SettingsPath, simulateBluetooth: true);
        services.Ble.StartWatching();
        // A fixed-address device: one with a rotating address is followed by name instead.
        var device = services.Ble.GetNearbyDevices().First(d => d.HasStableAddress);

        services.Devices.SetMonitoring(device.Uuid, true, out _);

        Assert.True(services.Ble.IsMonitoring(device.Uuid));
        Assert.Contains(device.Uuid, services.Settings.Settings.MonitoringUuids);
    }

    [Fact]
    public void Workstation_IsADryRun_ByDefault()
    {
        // Until real readings have been checked on this PC, nothing is locked for real.
        Assert.IsType<DryRunWorkstation>(_services.Workstation);
        Assert.True(_services.Automation.IsDryRun);
    }

    [Fact]
    public void TheDryRun_LooksForTheScreensaverOfThisPC()
    {
        var dryRun = Assert.IsType<DryRunWorkstation>(_services.Workstation); // a real one would start it

        Assert.Equal(WindowsWorkstation.IsScreensaverSet(), dryRun.StartScreensaver());
    }

    [Fact]
    public void Workstation_IsReal_WithLiveLocking()
    {
        // --live: for a test machine (the VM) only.
        using var services = new AppServices(SettingsPath, simulateBluetooth: true, liveLocking: true);

        Assert.IsType<WindowsWorkstation>(services.Workstation);
        Assert.False(services.Automation.IsDryRun);
    }

    [Theory]
    [InlineData(new string[0], false, false)]
    [InlineData(new[] { "--simulate" }, true, false)]
    [InlineData(new[] { "--live" }, false, true)]
    [InlineData(new[] { "--simulate", "--live" }, true, true)]
    public void StartupSwitches_AreRead(string[] args, bool simulate, bool live)
    {
        var options = StartupOptions.Parse(args, isDevelopmentBuild: true);

        Assert.Equal(simulate, options.SimulateBluetooth);
        Assert.Equal(live, options.LiveLocking);
    }

    [Fact]
    public void ARelease_NeverLocksForReal_OnSimulatedDevices()
    {
        // Simulated Phone is always close: --simulate --live would unlock the PC whenever it is locked.
        var options = StartupOptions.Parse(["--simulate", "--live"], isDevelopmentBuild: false);

        Assert.True(options.SimulateBluetooth);
        Assert.False(options.LiveLocking);
        Assert.True(StartupOptions.Parse(["--live"], isDevelopmentBuild: false).LiveLocking);
    }

    [Fact]
    public void TheTests_AreADevelopmentBuild()
    {
        Assert.True(BuildInfo.IsDevelopmentBuild);
    }

    [Fact]
    public void Bluetooth_IsReal_ByDefault()
    {
        Assert.False(_services.Ble.IsSimulated);
    }

    [Fact]
    public void Bluetooth_IsSimulated_WhenRequested()
    {
        using var services = new AppServices(SettingsPath, simulateBluetooth: true);

        Assert.True(services.Ble.IsSimulated);
        Assert.IsType<DryRunWorkstation>(services.Workstation);
    }

    [Fact]
    public void AnInvalidSettingsFile_FallsBackToDefaults()
    {
        var dir = Path.Combine(_testDir, "invalid");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, /*lang=json,strict*/ """{ "SignalTimeout": 0, "LockRssiThreshold": -10 }""");

        using var services = new AppServices(path);

        Assert.Equal(new Settings().SignalTimeout, services.Settings.Settings.SignalTimeout);
    }

    [Fact]
    public void Reactions_HearTheNews_InAWrittenOrder()
    {
        // The status line first, so it is current by the time a notification appears.
        Assert.Equal(
            [typeof(AutomationViewModel), typeof(LockNotifier), typeof(MediaPauser), typeof(EventScript), typeof(AutomaticUpdateChecks)],
            _services.Reactions.Parts.Select(p => p.GetType()));
        Assert.Same(_services.Automation, _services.Reactions.Parts[0]);
    }

    [Fact]
    public void TheTrayIcon_IsOnlyCreatedWhenTheAppAsks()
    {
        // The app shows it once the services exist; tests never do.
        Assert.Null(_services.Tray);
    }

    [Fact]
    public void Dispose_DisposesTheServices()
    {
        var services = new AppServices(SettingsPath, simulateBluetooth: true);

        services.Dispose();

        // The unlocker and the engine have let go of their sources: each one listener is free again.
        using var engine = services.Engine.Listen(_ => { }, _ => { });
        using var monitor = services.Monitor.Listen(_ => { });
    }

    [Fact]
    public void Dispose_IsSafeTwice()
    {
        var services = new AppServices(SettingsPath, simulateBluetooth: true);

        services.Dispose();
        services.Dispose();
    }
}
