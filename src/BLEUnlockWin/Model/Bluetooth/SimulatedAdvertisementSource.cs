using BLEUnlockWin.Model.Services;

namespace BLEUnlockWin.Model.Bluetooth;

/// <summary>
/// Simulated Bluetooth (--simulate, and the default in tests): three devices with fixed addresses and signal
/// strengths, advertised when scanning starts and then on every app tick. They reach the app through the same path
/// as real advertisements.
/// </summary>
public sealed class SimulatedAdvertisementSource : IAdvertisementSource
{
    /// <summary>The simulated devices. The tag is weaker than the default lock threshold (−80 dBm).</summary>
    public static readonly IReadOnlyList<(string Address, string Name, int Rssi)> Devices =
    [
        ("00:11:22:33:44:55", "Simulated Phone", -52),
        ("AA:BB:CC:DD:EE:FF", "Simulated Watch", -67),
        ("12:34:56:78:9A:BC", "Simulated Tag", -81),
    ];

    private bool _started;

    public event EventHandler<BleAdvertisement>? Received;

    /// <summary>Never raised: simulated Bluetooth doesn't fail.</summary>
    public event EventHandler<string>? Failed { add { } remove { } }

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
        foreach (var (address, name, rssi) in Devices)
        {
            Received?.Invoke(this, new BleAdvertisement(DeviceIdentity.ParseAddress(address), name, rssi,
                AddressType: BleAddressType.Public));
        }
    }
}
