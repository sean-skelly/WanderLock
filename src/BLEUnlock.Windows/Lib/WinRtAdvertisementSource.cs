using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using System.Runtime.InteropServices.WindowsRuntime; // IBuffer.ToArray

namespace BLEUnlock.Windows;

/// <summary>
/// Real BLE advertisements from the WinRT <see cref="BluetoothLEAdvertisementWatcher"/> (active scanning).
/// RSSI is <c>RawSignalStrengthInDBm</c> per advertisement (PLAN §4 Risk 3). The watcher raises events on a
/// thread-pool thread; they are posted to the given context (the UI thread in the app) for the one listener.
/// </summary>
/// <param name="context">Where to report; null reports on the watcher's thread.</param>
public sealed class WinRtAdvertisementSource(SynchronizationContext? context) : IAdvertisementSource, IDisposable
{
    private readonly SynchronizationContext? _context = context;
    private readonly SingleListener<(Action<BleAdvertisement> Received, Action<string> Failed)> _listener = new();
    private BluetoothLEAdvertisementWatcher? _watcher;

    public IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed)
    {
        ArgumentNullException.ThrowIfNull(received);
        ArgumentNullException.ThrowIfNull(failed);
        return _listener.Listen((received, failed));
    }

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
#pragma warning disable IDE0055 // aligned by hand
        var addressType = args.BluetoothAddressType switch
        {
            BluetoothAddressType.Public => BleAddressType.Public,
            BluetoothAddressType.Random => BleAddressType.Random,
            _                           => BleAddressType.Unspecified,
        };
#pragma warning restore IDE0055
        var advertisement = new BleAdvertisement(args.BluetoothAddress, args.Advertisement.LocalName,
            args.RawSignalStrengthInDBm, [.. args.Advertisement.ServiceUuids], manufacturerData, addressType);
        Report(() => _listener.Current.Received?.Invoke(advertisement));
    }

    private void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        // Success means we stopped it ourselves.
        if (args.Error != BluetoothError.Success)
            Report(() => _listener.Current.Failed?.Invoke(args.Error.ToString()));
    }

    private void Report(Action action)
    {
        if (_context is null)
            action();
        else
            _context.Post(_ => action(), null);
    }
}
