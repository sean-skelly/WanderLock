using System.ComponentModel;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// Phase 5: live RSSI shown in the device list and the automation panel.
/// </summary>
public class LiveRssiTests
{
    private const ulong PhoneAddress = 0x001122334455;

    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly DeviceViewModel _vm;

    public LiveRssiTests()
    {
        _ble = new BleService(TimeSpan.Zero, _source);
        _vm = new DeviceViewModel(_ble, TestStrings.English);
    }

    [Fact]
    public void Device_RaisesRssiChanged_OnlyWhenTheValueChanges()
    {
        var device = new Device(Guid.NewGuid());
        var changed = new List<string?>();
        device.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        device.Rssi = -60;
        device.Rssi = -60;

        Assert.Equal([nameof(Device.Rssi)], changed);
    }

    [Fact]
    public async Task Sample_UpdatesTheListedDevice_AndTheSelectedRssi()
    {
        _source.Advertise(PhoneAddress, -60, "Pixel");
        await _vm.ScanAsync();
        _vm.Device = _vm.Devices.Single();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)_vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _source.Advertise(PhoneAddress, -71);

        Assert.Equal(-71, _vm.Devices.Single().Rssi);
        Assert.Equal(-71, _vm.Rssi);
        Assert.Contains(nameof(DeviceViewModel.Rssi), changed);
    }

    [Fact]
    public async Task Sample_ForAnotherDevice_DoesNotRaiseSelectedRssi()
    {
        _source.Advertise(PhoneAddress, -60);
        await _vm.ScanAsync();
        _vm.Device = _vm.Devices.Single();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)_vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _source.Advertise(0xAABBCCDDEEFF, -50);

        Assert.DoesNotContain(nameof(DeviceViewModel.Rssi), changed);
    }

    [Fact]
    public async Task Dispose_StopsLiveUpdates()
    {
        _source.Advertise(PhoneAddress, -60);
        await _vm.ScanAsync();

        _vm.Dispose();
        _source.Advertise(PhoneAddress, -71);

        Assert.Equal(-60, _vm.Devices.Single().Rssi);
    }

    [Fact]
    public async Task ScanFailure_ShowsTheBluetoothError()
    {
        _source.StartException = new InvalidOperationException("RadioNotAvailable");

        await _vm.ScanAsync();

        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", _vm.StatusText);
    }

    [Fact]
    public void AutomationSignalText_ShowsTheSmoothedBestRssi()
    {
        var now = TimeSpan.FromSeconds(1000);
        var monitor = new ProximityMonitor(() => now, new Settings());
        var workstation = new DryRunWorkstation();
        var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.Zero), workstation, new Settings());
        var automation = new AutomationViewModel(monitor, engine, workstation, _vm, TestStrings.English);
        var phone = _ble.CreateDeviceGuid("00:11:22:33:44:55");
        Assert.Equal("Signal: none", automation.SignalText);

        monitor.SetMonitoredDevices([phone]);
        foreach (var rssi in new[] { -60, -90, -62 })
        {
            now += TimeSpan.FromSeconds(1);
            monitor.OnSample(phone, rssi);
        }
        automation.Refresh();

        Assert.Equal("Signal: -62 dBm (smoothed)", automation.SignalText);
    }
}
