namespace WanderLock.Bluetooth;

/// <summary>
/// Simulated Bluetooth (--simulate, and most tests): three devices with fixed addresses and signal
/// strengths, advertised when scanning starts and then on every app tick. They reach the app through the same path
/// as real advertisements.
/// </summary>
public sealed class SimulatedAdvertisementSource : IAdvertisementSource
{
    /// <summary>The simulated devices. The tag is weaker than the default lock threshold (−80 dBm).</summary>
    private static readonly BleAdvertisement[] Devices =
    [
        new(BleSender.FromAddress(0x001122334455, BleAddressType.Public), "Simulated Phone", -52),
        new(BleSender.FromAddress(0xAABBCCDDEEFF, BleAddressType.Public), "Simulated Watch", -67),
        new(BleSender.FromAddress(0x123456789ABC, BleAddressType.Public), "Simulated Tag", -81),
    ];

    private readonly SingleListener<Action<BleAdvertisement>> _listener = new();
    private bool _started;

    /// <summary>Simulated Bluetooth doesn't fail, so <paramref name="failed"/> is never called.</summary>
    public IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return _listener.Listen(received);
    }

    public bool IsSimulated => true;

    public void Start()
    {
        _started = true;
        Advertise();
    }

    public void Stop() => _started = false;

    public void Tick()
    {
        if (_started)
            Advertise();
    }

    private void Advertise()
    {
        foreach (var device in Devices)
            _listener.Current?.Invoke(device);
    }
}
