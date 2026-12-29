namespace BLEUnlock.Services;

/// <summary>
/// Applies the saved settings to the running services: at startup and after every change it hands the monitored,
/// paired and followed devices to Bluetooth, and after a change it also reconfigures the automation engine. The macOS
/// app does the same in AppDelegate, when it reads its preferences at launch and in each menu action.
/// </summary>
/// <remarks>The settings own these devices; nothing else hands them to Bluetooth.</remarks>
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

        HandDevicesToBluetooth();
        _listening = _settings.Listen(OnSettingsChanged);
    }

    public void Dispose() => _listening.Dispose();

    private void OnSettingsChanged()
    {
        HandDevicesToBluetooth();
        _engine.Configure(_settings.Settings);
    }

    private void HandDevicesToBluetooth()
    {
        _ble.SetMonitoredDevices(_settings.Settings.MonitoredDevices);
        _ble.SetPairedDevices(_settings.GetPairedIdentities());
        _ble.SetFollowedDevices(_settings.GetFollowedIdentities());
    }
}
