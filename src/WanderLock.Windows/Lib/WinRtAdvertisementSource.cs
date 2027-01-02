using System.Diagnostics.CodeAnalysis;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using System.Runtime.InteropServices.WindowsRuntime; // IBuffer.ToArray

namespace WanderLock.Windows;

/// <summary>
/// Real BLE advertisements from the WinRT <see cref="BluetoothLEAdvertisementWatcher"/> (active scanning).
/// RSSI is <c>RawSignalStrengthInDBm</c> per advertisement (DECISIONS.md 6). The watcher raises events on a
/// thread-pool thread; they are posted to the given context (the UI thread in the app) for the one listener.
/// </summary>
/// <param name="context">Where to report; null reports on the watcher's thread.</param>
public sealed class WinRtAdvertisementSource(SynchronizationContext? context) : IAdvertisementSource, IDisposable
{
    /// <summary>"The device is not ready for use": starting while Bluetooth is off.</summary>
    private const int DeviceNotReady = unchecked((int)0x800710DF);

    private readonly SynchronizationContext? _context = context;
    private readonly SingleListener<(Action<BleAdvertisement> Received, Action<string> Failed)> _listener = new();
    private BluetoothLEAdvertisementWatcher? _watcher;

    public IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed)
    {
        ArgumentNullException.ThrowIfNull(received);
        ArgumentNullException.ThrowIfNull(failed);
        return _listener.Listen((received, failed));
    }

    [ExcludeFromCodeCoverage(Justification = "Starts a real Bluetooth watcher")]
    public void Start()
    {
        // Always a new watcher: an aborted one can't be restarted, and one for a single maker would stay that way.
        DisposeWatcher();
        _watcher = CreateWatcher(companyId: null);
        try
        {
            _watcher.Start();
        }
        catch (Exception ex) // later errors arrive through Stopped
        {
            DisposeWatcher(); // the next try starts afresh
            throw new InvalidOperationException(FailureOf(ex), ex);
        }
    }

    /// <summary>
    /// A running watcher keeps its filter, so another one takes over. It starts before the old one stops: one signal may
    /// then be reported twice, but none is missed.
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Starts a real Bluetooth watcher")]
    public bool ListenOnlyTo(ushort? companyId)
    {
        if (_watcher is not { Status: BluetoothLEAdvertisementWatcherStatus.Started } old)
            return false;

        var next = CreateWatcher(companyId);
        try
        {
            next.Start();
        }
        catch (Exception) // the old one goes on, or reports why it can't
        {
            Release(next);
            return false;
        }
        _watcher = next;
        Release(old);
        return true;
    }

    /// <summary>What the watcher reports: what is sent with this maker's company ID, or everything if null.</summary>
    public static BluetoothLEAdvertisementFilter FilterFor(ushort? companyId)
    {
        var filter = new BluetoothLEAdvertisementFilter();
        if (companyId is { } id)
            filter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData { CompanyId = id });
        return filter;
    }

    [ExcludeFromCodeCoverage(Justification = "Creates a real Bluetooth watcher; FilterFor is tested")]
    private BluetoothLEAdvertisementWatcher CreateWatcher(ushort? companyId)
    {
        var watcher = new BluetoothLEAdvertisementWatcher(FilterFor(companyId)) { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += OnReceived;
        watcher.Stopped += OnStopped;
        return watcher;
    }

    [ExcludeFromCodeCoverage(Justification = "Stops a real Bluetooth watcher")]
    public void Stop() => _watcher?.Stop();

    public void Dispose() => DisposeWatcher();

    private void DisposeWatcher()
    {
        if (_watcher is null)
            return;
        Release(_watcher);
        _watcher = null;
    }

    [ExcludeFromCodeCoverage(Justification = "Stops a real Bluetooth watcher")]
    private void Release(BluetoothLEAdvertisementWatcher watcher)
    {
        watcher.Received -= OnReceived;
        watcher.Stopped -= OnStopped;
        watcher.Stop();
    }

    /// <summary>
    /// One received advertisement in the app's terms. Several manufacturer sections with the same company ID are
    /// rare; the first one is kept.
    /// </summary>
    public static BleAdvertisement ToAdvertisement(ulong address, string localName, short rssi, IEnumerable<Guid> services,
        IEnumerable<(ushort CompanyId, byte[] Data)> manufacturerSections, BluetoothAddressType addressType, bool isConnectable)
    {
        var manufacturerData = new Dictionary<ushort, byte[]>();
        foreach (var (companyId, data) in manufacturerSections)
            manufacturerData.TryAdd(companyId, data);
#pragma warning disable IDE0055 // aligned by hand
        var type = addressType switch
        {
            BluetoothAddressType.Public => BleAddressType.Public,
            BluetoothAddressType.Random => BleAddressType.Random,
            _                           => BleAddressType.Unspecified,
        };
#pragma warning restore IDE0055
        return new BleAdvertisement(BleSender.FromAddress(address, type), localName, rssi, [.. services], manufacturerData, isConnectable);
    }

    /// <summary>The failure a watcher's stop reports, or empty if it was stopped on purpose. When Bluetooth is turned
    /// off, Windows gives <see cref="BluetoothError.Success"/> too, and only the status says that the scan was aborted.</summary>
    public static string FailureOf(BluetoothError error, BluetoothLEAdvertisementWatcherStatus status) =>
        error != BluetoothError.Success ? error.ToString()
        : status == BluetoothLEAdvertisementWatcherStatus.Aborted ? nameof(BluetoothError.RadioNotAvailable)
        : "";

    /// <summary>The failure behind an exception from starting: the same as above if Bluetooth is off, else its message.</summary>
    public static string FailureOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.HResult == DeviceNotReady ? nameof(BluetoothError.RadioNotAvailable) : exception.Message;
    }

    [ExcludeFromCodeCoverage(Justification = "Raised only by a real watcher; ToAdvertisement is tested")]
    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        var advertisement = ToAdvertisement(args.BluetoothAddress, args.Advertisement.LocalName,
            args.RawSignalStrengthInDBm, args.Advertisement.ServiceUuids,
            args.Advertisement.ManufacturerData.Select(section => (section.CompanyId, section.Data.ToArray())),
            args.BluetoothAddressType, args.IsConnectable);
        Report(() => _listener.Current.Received?.Invoke(advertisement));
    }

    [ExcludeFromCodeCoverage(Justification = "Raised only by a real watcher; FailureOf is tested")]
    private void OnStopped(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementWatcherStoppedEventArgs args)
    {
        if (FailureOf(args.Error, sender.Status) is { Length: > 0 } failure)
            Report(() => _listener.Current.Failed?.Invoke(failure));
    }

    [ExcludeFromCodeCoverage(Justification = "Only called by the watcher's events")]
    private void Report(Action action)
    {
        if (_context is null)
            action();
        else
            _context.Post(_ => action(), null);
    }
}
