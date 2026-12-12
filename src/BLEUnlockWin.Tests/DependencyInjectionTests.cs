using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BLEUnlockWin.Tests;

public class DependencyInjectionTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;

    public DependencyInjectionTests()
    {
        _provider = DependencyInjection.ConfigureServices(SettingsPath);
    }

    private string SettingsPath => Path.Combine(_testDir, "settings.json");

    public void Dispose()
    {
        _provider.Dispose();
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, recursive: true);
    }

    [Fact]
    public void BleService_IsSingleton()
    {
        Assert.Same(_provider.GetRequiredService<BleService>(), _provider.GetRequiredService<BleService>());
    }

    [Fact]
    public void IDeviceService_ResolvesToTheSameBleService()
    {
        Assert.Same(_provider.GetRequiredService<BleService>(), _provider.GetRequiredService<IDeviceService>());
    }

    [Fact]
    public void SettingsService_IsSingleton_AndSharesBleService()
    {
        var settings = _provider.GetRequiredService<SettingsService>();

        Assert.Same(settings, _provider.GetRequiredService<SettingsService>());
        Assert.Same(_provider.GetRequiredService<BleService>(), settings.GetBleService());
    }

    [Fact]
    public void SettingsService_UsesConfiguredPath()
    {
        _provider.GetRequiredService<SettingsService>().SaveSettings();

        Assert.True(File.Exists(SettingsPath));
    }

    [Fact]
    public void NotificationService_InterfaceAndConcreteAreSameInstance()
    {
        Assert.Same(
            _provider.GetRequiredService<NotificationService>(),
            _provider.GetRequiredService<INotificationService>());
    }

    [Fact]
    public void SettingsViewModel_Resolves()
    {
        Assert.NotNull(_provider.GetRequiredService<SettingsViewModel>());
    }

    [Fact]
    public async Task DeviceViewModel_Resolves_AndPersistsMonitoringThroughSharedServices()
    {
        var viewModel = _provider.GetRequiredService<DeviceViewModel>();
        await viewModel.ScanAsync();
        viewModel.Device = viewModel.Devices[0];

        viewModel.ToggleMonitoringCommand.Execute(null);

        Assert.True(_provider.GetRequiredService<BleService>().IsMonitoring(viewModel.Devices[0].Uuid));
        Assert.Contains(viewModel.Devices[0].Uuid, _provider.GetRequiredService<SettingsService>().Settings.MonitoringUuids);
    }

    [Fact]
    public void AutomationPipeline_Resolves_AsSingletons()
    {
        var host = _provider.GetRequiredService<ProximityAutomationHost>();

        Assert.Same(host, _provider.GetRequiredService<ProximityAutomationHost>());
        Assert.Same(_provider.GetRequiredService<ProximityMonitor>(), _provider.GetRequiredService<ProximityMonitor>());
        Assert.Same(_provider.GetRequiredService<ProximityAutomationEngine>(), _provider.GetRequiredService<ProximityAutomationEngine>());
        Assert.NotNull(_provider.GetRequiredService<AutomationViewModel>());
    }

    [Fact]
    public void Workstation_IsDryRun_WhileBluetoothIsSimulated()
    {
        // Simulated RSSI must never lock the real PC (the simulated tag is below the lock threshold).
        Assert.IsType<DryRunWorkstation>(_provider.GetRequiredService<IWorkstation>());
    }

    [Fact]
    public void IdleTimeSource_IsWindowsImplementation()
    {
        Assert.IsType<WindowsIdleTimeSource>(_provider.GetRequiredService<IIdleTimeSource>());
    }

    [Fact]
    public void Bluetooth_IsReal_ByDefault()
    {
        Assert.IsType<WinRtAdvertisementSource>(_provider.GetRequiredService<IAdvertisementSource>());
        Assert.False(_provider.GetRequiredService<BleService>().IsSimulated);
    }

    [Fact]
    public void Bluetooth_IsSimulated_WhenRequested()
    {
        using var provider = DependencyInjection.ConfigureServices(SettingsPath, simulateBluetooth: true);

        Assert.True(provider.GetRequiredService<BleService>().IsSimulated);
        Assert.IsType<DryRunWorkstation>(provider.GetRequiredService<IWorkstation>());
    }

    [Fact]
    public void TrayMenu_Resolves_WithRegistryLaunchAtLogin()
    {
        Assert.NotNull(_provider.GetRequiredService<TrayMenuViewModel>());
        Assert.IsType<RegistryLaunchAtLogin>(_provider.GetRequiredService<ILaunchAtLogin>());
        Assert.NotNull(_provider.GetRequiredService<ITrayHost>());
    }

    [Fact]
    public void PowerEvents_AreWindowsImplementation()
    {
        Assert.IsType<WindowsPowerEvents>(_provider.GetRequiredService<ISystemPowerEvents>());
    }

    [Fact]
    public void InvalidSettingsFile_FallsBackToDefaultsForAutomation()
    {
        var dir = Path.Combine(_testDir, "invalid");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, """{ "SignalTimeout": 0, "LockRssiThreshold": -10 }""");

        using var provider = DependencyInjection.ConfigureServices(path);

        Assert.NotNull(provider.GetRequiredService<ProximityAutomationHost>());
    }

    [Fact]
    public void LockSideServices_UseTheWindowsImplementations()
    {
        Assert.IsType<WindowsSessionEvents>(_provider.GetRequiredService<ISessionEvents>());
        Assert.IsType<SmtcMediaSessions>(_provider.GetRequiredService<IMediaSessions>());
        Assert.IsType<ProcessLauncher>(_provider.GetRequiredService<IProcessLauncher>());
        Assert.NotNull(_provider.GetRequiredService<MediaPauser>());
        Assert.NotNull(_provider.GetRequiredService<EventScript>());
    }

    [Fact]
    public void LockNotifier_UsesWindowsToasts()
    {
        // The tray icon (the toasts' fallback) is only created if a toast fails, so this resolves without it.
        Assert.IsType<WindowsToastNotifier>(_provider.GetRequiredService<IToastNotifier>());
        Assert.NotNull(_provider.GetRequiredService<LockNotifier>());
    }

    [Fact]
    public void MainWindow_IsRegistered()
    {
        // MainWindow needs an STA thread to construct, so only check the registration exists.
        var isService = _provider.GetRequiredService<IServiceProviderIsService>();

        Assert.True(isService.IsService(typeof(MainWindow)));
    }
}
