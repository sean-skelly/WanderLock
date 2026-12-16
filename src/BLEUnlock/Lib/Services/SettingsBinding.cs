namespace BLEUnlock.Services;

/// <summary>
/// Applies the saved settings to the running services: at startup it registers the monitored and paired devices
/// with Bluetooth, and after every change it hands the paired devices to Bluetooth again and reconfigures the
/// automation engine. The macOS app does the same in AppDelegate, when it reads its preferences at launch and in
/// each menu action.
/// </summary>
/// <remarks>Monitoring changes reach Bluetooth directly, from the view model that makes them (<c>DeviceViewModel.SetMonitoring</c>).</remarks>
public sealed class SettingsBinding : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly IBleService _ble;
    private readonly ProximityAutomationEngine _engine;
    private readonly IDisposable _listening;

    /// <param name="engine">Reconfigured after each change.</param>
    public SettingsBinding(ISettingsService settings, IBleService ble, ProximityAutomationEngine engine)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));

        foreach (var device in _settings.Settings.MonitoringUuids)
            _ble.AddMonitoredDevice(device);
        _ble.SetPairedDevices(_settings.GetPairedIdentities());
        _ble.SetFollowedDevices(_settings.GetFollowedIdentities());

        _listening = _settings.Listen(OnSettingsChanged);
    }

    public void Dispose() => _listening.Dispose();

    private void OnSettingsChanged()
    {
        _ble.SetPairedDevices(_settings.GetPairedIdentities());
        _ble.SetFollowedDevices(_settings.GetFollowedIdentities());
        _engine.Configure(_settings.Settings);
    }
}
