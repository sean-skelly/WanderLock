using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Connects <see cref="BleService"/> to the proximity engine: starts scanning, forwards RSSI samples and
/// monitored-set changes to the <see cref="ProximityMonitor"/>, drives the engine's 1 Hz <see cref="Tick"/>,
/// and suspends monitoring while the system is asleep or Bluetooth is unavailable.
/// </summary>
/// <remarks>
/// Single-threaded like the monitor and engine: the app calls <see cref="Tick"/> from a UI-thread timer,
/// and the advertisement source and power events post to that thread.
/// </remarks>
public sealed class ProximityAutomationHost : IDisposable
{
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ISystemPowerEvents? _power;
    private bool _started;
    private bool _asleep;
    private bool _suspended;

    /// <param name="power">System sleep/wake notifications; monitoring is suspended while asleep.</param>
    public ProximityAutomationHost(BleService ble, ProximityMonitor monitor, ProximityAutomationEngine engine,
        ISystemPowerEvents? power = null)
    {
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _power = power;
    }

    /// <summary>
    /// Start scanning, copy the current monitored set to the monitor and start following changes and samples.
    /// </summary>
    public void Start()
    {
        if (_started)
            return;
        _started = true;

        _ble.MonitoredDevicesChanged += OnMonitoredDevicesChanged;
        _ble.RssiSampleReceived += OnRssiSample;
        _ble.BluetoothAvailabilityChanged += OnBluetoothAvailabilityChanged;
        if (_power != null)
        {
            _power.Suspending += OnSuspending;
            _power.Resumed += OnResumed;
        }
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

        _ble.EnsureWatching();
        _ble.EmitSimulatedSamples();
        _engine.Tick();
    }

    public void Dispose()
    {
        if (!_started)
            return;
        _started = false;

        _ble.MonitoredDevicesChanged -= OnMonitoredDevicesChanged;
        _ble.RssiSampleReceived -= OnRssiSample;
        _ble.BluetoothAvailabilityChanged -= OnBluetoothAvailabilityChanged;
        if (_power != null)
        {
            _power.Suspending -= OnSuspending;
            _power.Resumed -= OnResumed;
        }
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

    private void OnSuspending(object? sender, EventArgs e)
    {
        _asleep = true;
        UpdateSuspension();
    }

    private void OnResumed(object? sender, EventArgs e)
    {
        _asleep = false;
        UpdateSuspension();
    }

    private void OnBluetoothAvailabilityChanged(object? sender, EventArgs e) => UpdateSuspension();

    private void OnMonitoredDevicesChanged(object? sender, EventArgs e) =>
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());

    private void OnRssiSample(object? sender, RssiSample sample) =>
        _monitor.OnSample(sample.Device, sample.Rssi);
}
