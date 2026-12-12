using BLEUnlockWin.Model.Services;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using System.Runtime.InteropServices.WindowsRuntime; // IBuffer.ToArray

namespace BLEUnlockWin.Platform;

/// <summary>
/// Real BLE advertisements from the WinRT <see cref="BluetoothLEAdvertisementWatcher"/> (active scanning).
/// RSSI is <c>RawSignalStrengthInDBm</c> per advertisement (PLAN §4 Risk 3). The watcher raises events on a
/// thread-pool thread; they are posted to the given context (the UI thread in the app).
/// </summary>
public sealed class WinRtAdvertisementSource : IAdvertisementSource, IDisposable
{
    private readonly SynchronizationContext? _context;
    private BluetoothLEAdvertisementWatcher? _watcher;

    /// <param name="context">Where to raise the events; null raises them on the watcher's thread.</param>
    public WinRtAdvertisementSource(SynchronizationContext? context)
    {
        _context = context;
    }

    public event EventHandler<BleAdvertisement>? Received;
    public event EventHandler<string>? Failed;

    public void Start()
    {
        // An aborted watcher is replaced rather than restarted.
        if (_watcher is { Status: BluetoothLEAdvertisementWatcherStatus.Aborted })
            DisposeWatcher();

        if (_watcher is null)
        {
            _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            _watcher.Received += OnReceived;
            _watcher.Stopped += OnStopped;
        }

        // Errors such as the radio being off usually arrive asynchronously through Stopped.
        _watcher.Start();
    }

    public void Stop() => _watcher?.Stop();

    public void Dispose() => DisposeWatcher();

    private void DisposeWatcher()
    {
        if (_watcher is null)
            return;
        _watcher.Received -= OnReceived;
        _watcher.Stopped -= OnStopped;
        _watcher.Stop();
        _watcher = null;
    }

    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        // Several sections with the same company ID are rare; the first one is kept.
        var manufacturerData = new Dictionary<ushort, byte[]>();
        foreach (var section in args.Advertisement.ManufacturerData)
        {
            if (!manufacturerData.ContainsKey(section.CompanyId))
                manufacturerData[section.CompanyId] = section.Data.ToArray();
        }
        var addressType = args.BluetoothAddressType switch
        {
            BluetoothAddressType.Public => BleAddressType.Public,
            BluetoothAddressType.Random => BleAddressType.Random,
            _ => BleAddressType.Unspecified,
        };
        var advertisement = new BleAdvertisement(args.BluetoothAddress, args.Advertisement.LocalName,
            args.RawSignalStrengthInDBm, args.Advertisement.ServiceUuids.ToList(), manufacturerData, addressType);
        Raise(() => Received?.Invoke(this, advertisement));
    }

    private void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        // Success means we stopped it ourselves.
        if (args.Error != BluetoothError.Success)
            Raise(() => Failed?.Invoke(this, args.Error.ToString()));
    }

    private void Raise(Action action)
    {
        if (_context is null)
            action();
        else
            _context.Post(_ => action(), null);
    }
}
