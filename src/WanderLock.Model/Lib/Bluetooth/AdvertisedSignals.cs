namespace WanderLock.Bluetooth;

/// <summary>What was heard from an address (<see cref="DeviceDescriptions.Signals"/>).</summary>
[Flags]
public enum AdvertisedSignals
{
    /// <summary>Nothing that tells about the device.</summary>
    None = 0,

    /// <summary>Apple's Find My or AirPlay, which its devices send from an address of their own.</summary>
    Extra = 1,

    /// <summary>Anything else: a name, a service, or other data.</summary>
    Other = 2,
}
