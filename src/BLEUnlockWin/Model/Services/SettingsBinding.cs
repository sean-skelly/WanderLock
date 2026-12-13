using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Applies the saved settings to the running services: at startup it registers the monitored and paired devices
/// with Bluetooth, and after every change it hands the paired devices to Bluetooth again and reconfigures the
/// automation engine. The macOS app does the same in AppDelegate, when it reads its preferences at launch and in
/// each menu action.
/// </summary>
/// <remarks>Monitoring changes reach Bluetooth directly (<see cref="ViewModel.DeviceViewModel.SetMonitoring"/>).</remarks>
public sealed class SettingsBinding : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly IBleService _ble;
    private readonly ProximityAutomationEngine? _engine;

    /// <param name="engine">Reconfigured after each change; null when only Bluetooth is bound (tests).</param>
    public SettingsBinding(ISettingsService settings, IBleService ble, ProximityAutomationEngine? engine = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _engine = engine;

        foreach (var device in _settings.Settings.MonitoringUuids)
            _ble.AddMonitoredDevice(device);
        _ble.SetPairedDevices(_settings.GetPairedIdentities());

        _settings.SettingsChanged += OnSettingsChanged;
    }

    public void Dispose() => _settings.SettingsChanged -= OnSettingsChanged;

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        _ble.SetPairedDevices(_settings.GetPairedIdentities());
        _engine?.Configure(_settings.Settings);
    }
}
