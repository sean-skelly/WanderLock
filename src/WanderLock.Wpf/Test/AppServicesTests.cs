using System.Security.Principal;

namespace WanderLock.Wpf.Test;

/// <summary>
/// The app's composition root: every service created once, in a written order, and disposed in reverse.
/// </summary>
public sealed class AppServicesTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "WanderLockTests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;

    public AppServicesTests()
    {
        _services = new AppServices(SettingsPath, dryRun: true); // so no test can lock this PC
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

        Assert.Contains($"\"SavedBy\": \"{BuildInfo.Version}\"", File.ReadAllText(SettingsPath)); // SET-6
    }

    [Fact]
    public void Updates_AreInTheMenu_WithAutomaticChecksOff() // UPD-1, UPD-2
    {
        var english = _services.Strings;
        var setup = _services.TrayMenu.BuildMenu().Single(i => i.Text == english[Text.Setup]);
        var updates = setup.Children.Single(i => i.Key == "updates");

        Assert.Equal([english[Text.AutomaticallyCheckForUpdates], english[Text.CheckForUpdates]], updates.Children.Select(i => i.Text));
        Assert.False(updates.Children[0].IsChecked);
    }

    [Fact]
    public void ThePassword_IsBesideTheGivenSettings()
    {
        Assert.False(_services.Passwords.HasPassword);

        var folder = Directory.CreateDirectory(Path.Combine(_testDir, "data")).FullName;
        File.WriteAllBytes(Path.Combine(folder, WindowsIdentity.GetCurrent().User!.Value + ".bin"), [1]);

        Assert.True(_services.Passwords.HasPassword);
    }

    [Fact]
    public void TheLog_IsBesideTheGivenSettings_FromStartToStop()
    {
        _services.Settings.Change(s => s.AwayRssiThreshold = -85);
        _services.Dispose();

        var lines = File.ReadAllLines(Assert.Single(Directory.GetFiles(Path.Combine(_testDir, "logs"))));
        Assert.Contains(" Started: ", lines[0]);
        Assert.Contains(", dry run, Windows ", lines[0]);
        Assert.Contains("Settings: BackRssiThreshold -60, AwayRssiThreshold -80, ", lines[1]);
        Assert.Contains(lines, l => l.EndsWith("Setting changed: AwayRssiThreshold -80 to -85"));
        Assert.Single(lines, l => l.Contains(" State: unlock support ") && l.Contains(", password ") && l.Contains(", starts with Windows: "));
        Assert.Single(lines, l => l.Contains(" The system's last full start was ") && l.EndsWith(" min ago")); // in a dry run, it doesn't know about the lock
        Assert.EndsWith("Stopped", lines[^1]);
    }

    [Fact]
    public void TheLog_SaysWhenTheRunBeforeDidNotCloseNormally()
    {
        const string abrupt = "The last run didn't close normally";
        var log = Assert.Single(Directory.GetFiles(Path.Combine(_testDir, "logs")));
        var cutOff = File.ReadAllText(log); // as if the app had been ended by force here
        _services.Dispose();

        new AppServices(SettingsPath, dryRun: true).Dispose();
        Assert.DoesNotContain(abrupt, File.ReadAllText(log));

        File.WriteAllText(log, cutOff);
        new AppServices(SettingsPath, dryRun: true).Dispose();
        Assert.Contains(abrupt, File.ReadAllText(log));
    }

    [Fact]
    public void TheLog_FollowsTheChosenDetail()
    {
        _services.Settings.Change(s => s.LogDetail = LogDetail.Off);
        var before = File.ReadAllText(Directory.GetFiles(Path.Combine(_testDir, "logs"))[0]);

        _services.Log.Info($"not wanted");

        Assert.Equal(before, File.ReadAllText(Directory.GetFiles(Path.Combine(_testDir, "logs"))[0]));
    }

    [Fact]
    public void WithTheLogOff_NothingIsWritten_FromTheStart()
    {
        _services.Settings.Change(s => s.LogDetail = LogDetail.Off);
        _services.Dispose();
        Directory.Delete(Path.Combine(_testDir, "logs"), recursive: true);

        new AppServices(SettingsPath, dryRun: true).Dispose();

        Assert.False(Directory.Exists(Path.Combine(_testDir, "logs")));
    }

    [Fact]
    public void ALogTurnedOnLater_StartsWithWhatIsRunning()
    {
        _services.Settings.Change(s => s.LogDetail = LogDetail.Off);
        _services.Dispose();
        Directory.Delete(Path.Combine(_testDir, "logs"), recursive: true);

        using var services = new AppServices(SettingsPath, dryRun: true);
        services.Settings.Change(s => s.LogDetail = LogDetail.Normal);

        var lines = File.ReadAllLines(Assert.Single(Directory.GetFiles(Path.Combine(_testDir, "logs"))));
        Assert.Contains(" Still running: ", lines[0]);
        Assert.Contains(" Settings: ", lines[1]);
        Assert.Contains(" State: ", lines[2]);
        Assert.EndsWith("Setting changed: LogDetail Off to Normal", lines[3]);
    }

    [Fact]
    public void WhetherDevicesCanBeIdentified_IsLogged_WhileTheLogIsDetailed()
    {
        _services.IdentifyLog.Tick();
        _services.Settings.Change(s => s.LogDetail = LogDetail.Detailed);

        _services.IdentifyLog.Tick();

        var log = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(_testDir, "logs"))));
        Assert.Equal(2, log.Split("Identify unavailable: no devices to ask").Length);
    }

    [Fact]
    public void AnErrorWhileStarting_IsLogged_WithWhereItHappened()
    {
        var folder = Path.Combine(_testDir, "broken");
        var path = Path.Combine(folder, "settings.json");

        Assert.Throws<InvalidOperationException>(() =>
            new AppServices(path, simulateBluetooth: false, dryRun: true, created: () => throw new InvalidOperationException("broken")));

        var log = File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(folder, "logs"))));
        Assert.Contains("Starting failed: System.InvalidOperationException: broken", log);
        Assert.Contains("at WanderLock.", log);
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """{ "FollowedDevices": [null] }""")]
    [InlineData(/*lang=json,strict*/ """{ "PendingUpdate": { } }""")]
    public void ADamagedSettingsFile_DoesNotKeepTheAppFromStarting(string json)
    {
        var folder = Path.Combine(_testDir, "damaged");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, json);

        using var services = new AppServices(path, dryRun: true);

        Assert.NotNull(services.TrayMenu);
    }

    [Fact]
    public void SimulatedDevices_AreNotLogged()
    {
        var folder = Path.Combine(_testDir, "simulated");
        using var services = new AppServices(Path.Combine(folder, "settings.json"), simulateBluetooth: true, dryRun: true);

        Assert.Same(NoLog.Instance, services.Log);
        Assert.False(Directory.Exists(Path.Combine(folder, "logs")));
    }

    [Fact]
    public void TheMenuAndBluetooth_ShareTheSameServices()
    {
        // Simulated devices, so the test doesn't depend on real ones nearby.
        using var services = new AppServices(SettingsPath, simulateBluetooth: true, dryRun: true);
        services.Ble.StartWatching();
        // A fixed-address device: one with a rotating address is followed by name instead.
        var device = services.Ble.GetNearbyDevices().First(d => d.HasStableAddress);

        services.Devices.SetMonitoring(device.Uuid, true, out _);

        Assert.True(services.Ble.IsMonitoring(device.Uuid));
        Assert.Contains(device.Uuid, services.Settings.Settings.MonitoredDevices);
    }

    [Fact]
    public void Workstation_IsReal_ByDefault()
    {
        // Nothing is monitored and nothing ticks here, so the test can't lock this PC.
        using var services = new AppServices(SettingsPath, simulateBluetooth: true);

        Assert.IsType<WindowsWorkstation>(services.Workstation);
        Assert.False(services.Automation.IsDryRun);
    }

    [Fact]
    public void Workstation_IsADryRun_WhenRequested() // LOCK-28
    {
        Assert.IsType<DryRunWorkstation>(_services.Workstation);
        Assert.True(_services.Automation.IsDryRun);
    }

    [Theory]
    [InlineData(new string[0], false, false)]
    [InlineData(new[] { "--dry-run" }, false, true)]
    [InlineData(new[] { "--live" }, false, false)] // the default; older instructions use it
    [InlineData(new[] { "--live", "--dry-run" }, false, true)]
    [InlineData(new[] { "--simulate" }, true, true)]
    [InlineData(new[] { "--simulate", "--live" }, true, false)]
    [InlineData(new[] { "--simulate", "--live", "--dry-run" }, true, true)]
    public void StartupSwitches_AreRead(string[] args, bool simulate, bool dryRun) // LOCK-28
    {
        var options = StartupOptions.Parse(args, isDevelopmentBuild: true);

        Assert.Equal(simulate, options.SimulateBluetooth);
        Assert.Equal(dryRun, options.DryRun);
    }

    [Fact]
    public void ARelease_LocksForReal_ButNeverOnSimulatedDevices() // LOCK-28
    {
        // Simulated Phone is always close: --simulate --live would unlock the PC whenever it is locked.
        Assert.False(StartupOptions.Parse([], isDevelopmentBuild: false).DryRun);
        Assert.True(StartupOptions.Parse(["--dry-run"], isDevelopmentBuild: false).DryRun);
        Assert.True(StartupOptions.Parse(["--simulate"], isDevelopmentBuild: false).DryRun);
        Assert.True(StartupOptions.Parse(["--simulate", "--live"], isDevelopmentBuild: false).DryRun);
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
        using var services = new AppServices(SettingsPath, simulateBluetooth: true, dryRun: true);

        Assert.True(services.Ble.IsSimulated);
        Assert.IsType<DryRunWorkstation>(services.Workstation);
    }

    [Fact]
    public void AnInvalidSettingsFile_FallsBackToDefaults()
    {
        var dir = Path.Combine(_testDir, "invalid");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, /*lang=json,strict*/ """{ "SignalTimeout": 0, "AwayRssiThreshold": -10 }""");

        using var services = new AppServices(path, dryRun: true);

        Assert.Equal(new Settings().SignalTimeout, services.Settings.Settings.SignalTimeout);
    }

    [Fact]
    public void Reactions_HearTheNews_InAWrittenOrder()
    {
        // The log first, so a lock is on record whatever the others do; the status line before the notification appears.
        Assert.Equal(
            [typeof(AutomationLog), typeof(SignalLog), typeof(AutomationViewModel), typeof(LockNotifier), typeof(MediaPauser), typeof(EventScript), typeof(AutomaticUpdateChecks)],
            _services.Reactions.Parts.Select(p => p.GetType()));
        Assert.Same(_services.Automation, _services.Reactions.Parts[2]);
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
        var services = new AppServices(SettingsPath, simulateBluetooth: true, dryRun: true);

        services.Dispose();

        // The unlocker and the engine have let go of their sources: each one listener is free again.
        using var engine = services.Engine.Listen(_ => { }, _ => { });
        using var monitor = services.Monitor.Listen(_ => { });
    }

    [Fact]
    public void Dispose_IsSafeTwice()
    {
        var services = new AppServices(SettingsPath, simulateBluetooth: true, dryRun: true);

        services.Dispose();
        services.Dispose();
    }
}
