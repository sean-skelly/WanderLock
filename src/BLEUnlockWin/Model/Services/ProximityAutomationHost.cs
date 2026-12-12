using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Connects <see cref="BleService"/> to the proximity engine: forwards RSSI samples and monitored-set
/// changes to the <see cref="ProximityMonitor"/>, and drives the engine's 1 Hz <see cref="Tick"/>.
/// </summary>
/// <remarks>
/// Single-threaded like the monitor and engine: the app calls <see cref="Tick"/> from a UI-thread timer.
/// In Phase 5 real advertisement samples must be marshalled to that thread before reaching the monitor.
/// </remarks>
public sealed class ProximityAutomationHost : IDisposable
{
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ISystemPowerEvents? _power;
    private bool _started;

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
    /// Copy the current monitored set to the monitor and start following changes and samples.
    /// </summary>
    public void Start()
    {
        if (_started)
            return;
        _started = true;

        _ble.MonitoredDevicesChanged += OnMonitoredDevicesChanged;
        _ble.RssiSampleReceived += OnRssiSample;
        if (_power != null)
        {
            _power.Suspending += OnSuspending;
            _power.Resumed += OnResumed;
        }
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());
    }

    /// <summary>
    /// Once a second: deliver the simulated readings, then fire deadlines and pending lock checks.
    /// </summary>
    public void Tick()
    {
        if (!_started)
            return;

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
        if (_power != null)
        {
            _power.Suspending -= OnSuspending;
            _power.Resumed -= OnResumed;
        }
    }

    private void OnSuspending(object? sender, EventArgs e) => _engine.Suspend();

    private void OnResumed(object? sender, EventArgs e) => _engine.Resume();

    private void OnMonitoredDevicesChanged(object? sender, EventArgs e) =>
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());

    private void OnRssiSample(object? sender, RssiSample sample) =>
        _monitor.OnSample(sample.Device, sample.Rssi);
}
