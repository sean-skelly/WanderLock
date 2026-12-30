using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace WanderLock.Windows;

/// <summary>
/// The names Windows keeps for paired Bluetooth LE devices. Windows lists them within milliseconds and reports
/// each pairing, removal and new name, on a thread-pool thread; no connection is made.
/// </summary>
public sealed class WindowsPairedDeviceNames : IPairedDeviceNames, IDisposable
{
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DeviceInformation> _devices = [];
    private readonly DeviceWatcher _watcher;
    private volatile IReadOnlyDictionary<Guid, string> _names = new Dictionary<Guid, string>();

    [ExcludeFromCodeCoverage(Justification = "Watches the devices paired with this PC; ByDevice is tested")]
    public WindowsPairedDeviceNames()
    {
        _watcher = DeviceInformation.CreateWatcher(
            BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), [AddressProperty]);
        _watcher.Added += (_, device) => Change(() => _devices[device.Id] = device);
        _watcher.Updated += (_, update) => Change(() =>
        {
            if (_devices.TryGetValue(update.Id, out var device))
                device.Update(update);
        });
        _watcher.Removed += (_, update) => Change(() => _devices.Remove(update.Id));
        _watcher.Start();
    }

    public IReadOnlyDictionary<Guid, string> Names => _names;

    /// <summary>
    /// The devices' names by device ID, which comes from the address. Left out: an address that can't be read, and a
    /// device without a name, for which Windows may say "Bluetooth" and the address.
    /// </summary>
    public static IReadOnlyDictionary<Guid, string> ByDevice(IEnumerable<(string Address, string Name)> devices)
    {
        var names = new Dictionary<Guid, string>();
        foreach (var (address, name) in devices)
        {
            if (string.IsNullOrWhiteSpace(name)
                || name.Equals($"Bluetooth {address}", StringComparison.OrdinalIgnoreCase)
                || !ulong.TryParse(address.Replace(":", ""), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number))
                continue;
            names[DeviceIdentity.IdFor(DeviceIdentity.FormatAddress(number))] = name.Trim();
        }
        return names;
    }

    [ExcludeFromCodeCoverage(Justification = "Only called by the watcher's events")]
    private void Change(Action change)
    {
        lock (_lock)
        {
            change();
            _names = ByDevice(_devices.Values.Select(d =>
                (d.Properties.GetValueOrDefault(AddressProperty) as string ?? "", d.Name)));
        }
    }

    [ExcludeFromCodeCoverage(Justification = "Stops the watcher")]
    public void Dispose()
    {
        if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            _watcher.Stop();
    }
}
