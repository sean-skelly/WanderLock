namespace BLEUnlock.Services;

/// <summary>
/// Connects <see cref="BleService"/> to the proximity engine: starts scanning, forwards RSSI samples and
/// monitored-set changes to the <see cref="ProximityMonitor"/>, drives the engine's 1 Hz <see cref="Tick"/>,
/// and suspends monitoring while the system is asleep or Bluetooth is unavailable.
/// </summary>
/// <remarks>
/// Single-threaded like the monitor and engine: the app calls <see cref="Tick"/> from a UI-thread timer,
/// and the advertisement source and power events post to that thread.
/// </remarks>
/// <param name="power">System sleep/wake notifications; monitoring is suspended while asleep.</param>
public sealed class ProximityAutomationHost(IBleService ble, ProximityMonitor monitor, ProximityAutomationEngine engine,
    ISystemPowerEvents power) : IDisposable
{
    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly ProximityAutomationEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    private readonly ISystemPowerEvents _power = power ?? throw new ArgumentNullException(nameof(power));
    private IDisposable? _bleListening;
    private IDisposable? _powerListening;
    private bool _started;
    private bool _asleep;
    private bool _suspended;

    /// <summary>
    /// Start scanning, copy the current monitored set to the monitor and start following changes and samples.
    /// </summary>
    public void Start()
    {
        if (_started)
            return;
        _started = true;

        _bleListening = _ble.Listen(OnRssiSample, OnMonitoredDevicesChanged);
        _ble.BluetoothAvailabilityChanged += OnBluetoothAvailabilityChanged;
        _powerListening = _power.Listen(OnSuspending, OnResumed);
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());
        _ble.StartWatching();
        UpdateSuspension();
    }

    /// <summary>
    /// Once a second: retry Bluetooth if it failed, deliver simulated readings (simulation only),
    /// then fire deadlines and pending lock checks.
    /// </summary>
    public void Tick()
    {
        if (!_started)
            return;

        _ble.Tick();
        _engine.Tick();
    }

    public void Dispose()
    {
        if (!_started)
            return;
        _started = false;

        _bleListening?.Dispose();
        _bleListening = null;
        _ble.BluetoothAvailabilityChanged -= OnBluetoothAvailabilityChanged;
        _powerListening?.Dispose();
        _powerListening = null;
    }

    /// <summary>
    /// Suspend while asleep or while Bluetooth is unavailable; resume only when neither applies.
    /// </summary>
    private void UpdateSuspension()
    {
        var suspend = _asleep || !_ble.IsBluetoothAvailable;
        if (suspend == _suspended)
            return;
        _suspended = suspend;

        if (suspend)
            _engine.Suspend();
        else
            _engine.Resume();
    }

    private void OnSuspending()
    {
        _asleep = true;
        UpdateSuspension();
    }

    private void OnResumed()
    {
        _asleep = false;
        UpdateSuspension();
    }

    private void OnBluetoothAvailabilityChanged(object? sender, EventArgs e) => UpdateSuspension();

    private void OnMonitoredDevicesChanged() =>
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());

    private void OnRssiSample(RssiSample sample) =>
        _monitor.OnSample(sample.Device, sample.Rssi);
}
