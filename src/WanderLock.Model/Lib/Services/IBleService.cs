namespace WanderLock.Services;

/// <summary>
/// Bluetooth as the rest of the app sees it: devices heard nearby, the monitored set, and the stream of RSSI
/// readings (the macOS app's BLE class). Implemented by <see cref="BleService"/>. A class that only needs device
/// names or Bluetooth's availability takes <see cref="IDeviceDirectory"/> or <see cref="IBluetoothStatus"/> instead.
/// </summary>
public interface IBleService : IDeviceDirectory, IBluetoothStatus
{
    /// <summary>
    /// Report every RSSI reading of a device to <paramref name="sampleReceived"/>, and each change of the monitored
    /// set to <paramref name="monitoredDevicesChanged"/>, until the returned handle is disposed. The one listener is
    /// the automation host, which feeds the proximity monitor.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    IDisposable Listen(Action<RssiSample> sampleReceived, Action monitoredDevicesChanged);

    /// <summary>Start continuous scanning.</summary>
    void StartWatching();

    /// <summary>Called once a second: retries scanning after a failure.</summary>
    void Tick();

    /// <summary>
    /// Listen to all devices for a while, as the user looks at the list: otherwise only those of the chosen devices' maker
    /// may be heard, which takes less processor time. Call it again for as long as that lasts.
    /// </summary>
    void ListenToAllForNow();

    /// <summary>The devices heard recently, strongest first, without waiting.</summary>
    List<Device> GetNearbyDevices();

    /// <summary>
    /// The devices to monitor; replaces any set before. The settings own the set: change it there
    /// (<c>Settings.MonitoredDevices</c>), and <see cref="SettingsBinding"/> hands it over.
    /// </summary>
    void SetMonitoredDevices(IEnumerable<Guid> devices);

    /// <summary>The devices being monitored (a copy).</summary>
    HashSet<Guid> GetMonitoredUuids();

    /// <summary>The devices followed by the name they give; replaces any set before.</summary>
    void SetFollowedDevices(IEnumerable<FollowedIdentity> devices);

    /// <summary>
    /// Read the name a listed device gives over a brief connection; null if it can't be read. It is then listed under
    /// that name, until it changes its address or isn't heard for a while.
    /// </summary>
    Task<IdentifiedName?> ReadDeviceNameAsync(Guid id, CancellationToken token = default);
}
