namespace WanderLock.Services;

/// <summary>
/// Connects <see cref="BleService"/> to the proximity engine: starts scanning, forwards RSSI samples and
/// monitored-set changes to the <see cref="ProximityMonitor"/>, drives the engine's 1 Hz <see cref="Tick"/>,
/// tells the <see cref="SignalLog"/> about the samples that count, and suspends monitoring while the system is asleep or Bluetooth is unavailable.
/// </summary>
/// <remarks>
/// Single-threaded like the monitor and engine: the app calls <see cref="Tick"/> from a UI-thread timer,
/// and the advertisement source and power events post to that thread.
/// </remarks>
/// <param name="power">System sleep/wake notifications; monitoring is suspended while asleep.</param>
/// <param name="log">Told when sleep, Bluetooth or a pause of the app interrupts monitoring.</param>
public sealed class ProximityAutomationHost(IBleService ble, ProximityMonitor monitor, ProximityAutomationEngine engine,
    SignalLog signalLog, ISystemPowerEvents power, ILog log) : IDisposable
{
    /// <summary>A longer time between two ticks is logged as a pause.</summary>
    public static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(5);

    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly ProximityAutomationEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    private readonly SignalLog _signalLog = signalLog ?? throw new ArgumentNullException(nameof(signalLog));
    private readonly ISystemPowerEvents _power = power ?? throw new ArgumentNullException(nameof(power));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly StepRunner _steps = new(log);
    private IDisposable? _bleListening;
    private IDisposable? _powerListening;
    private bool _started;
    private bool _asleep;
    private bool _suspended;
    private TimeSpan? _lastTickAt; // null after a sleep, which is no pause of the app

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
    /// then fire deadlines and pending lock checks, and log how the signal stands after them. One that fails doesn't stop the others.
    /// </summary>
    public void Tick()
    {
        if (!_started)
            return;

        NoticePause();
        _steps.Run("Updating Bluetooth", _ble.Tick);
        _steps.Run("Locking", _engine.Tick);
        _steps.Run("Logging the signal", _signalLog.Tick);
    }

    /// <summary>A laptop with Modern Standby may sleep without announcing it, and then the app can't have seen anything.</summary>
    private void NoticePause()
    {
        var now = _monitor.Now;
        if (!_asleep && now - _lastTickAt is { } pause && pause > LongestPause)
            _log.Info($"The app stood still for {pause.TotalSeconds:0} s: it hung, or the PC slept without announcing it");
        _lastTickAt = now;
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
        {
            _engine.Suspend();
            _signalLog.Suspend();
        }
        else
            _engine.Resume();
    }

    private void OnSuspending()
    {
        _asleep = true;
        _log.Info($"The PC goes to sleep");
        UpdateSuspension();
    }

    private void OnResumed()
    {
        _asleep = false;
        _lastTickAt = null;
        _log.Info($"The PC woke up");
        UpdateSuspension();
    }

    private void OnBluetoothAvailabilityChanged(object? sender, EventArgs e)
    {
        if (_ble.IsBluetoothAvailable)
            _log.Info($"Bluetooth works again");
        else
            _log.Info($"Bluetooth doesn't work: {_ble.LastBluetoothError}");
        UpdateSuspension();
    }

    private void OnMonitoredDevicesChanged() =>
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());

    private void OnRssiSample(RssiSample sample)
    {
        if (_monitor.OnSample(sample.Device, sample.Rssi))
            _signalLog.OnSample(sample);
    }
}
