namespace BLEUnlock.Bluetooth;

/// <summary>The kind of device an advertisement comes from (shown for devices without a name).</summary>
public enum DeviceKind
{
    /// <summary>Apple Nearby Info or Handoff: an iPhone, iPad, Mac or Watch.</summary>
    AppleNearby,

    /// <summary>Apple Proximity Pairing: AirPods or Beats.</summary>
    AppleAudio,

    /// <summary>Apple AirPlay Target: an Apple TV, HomePod or Mac.</summary>
    AppleAirPlay,

    /// <summary>Apple Find My: an AirTag, a Find My accessory, or an Apple device away from its owner.</summary>
    FindMy,

    /// <summary>Google Fast Pair (mostly headphones).</summary>
    FastPair,

    /// <summary>A Tile tracker.</summary>
    Tile,

    /// <summary>A heart rate monitor (Heart Rate service).</summary>
    HeartRate,

    /// <summary>A keyboard, mouse or other input device (HID over GATT).</summary>
    InputDevice,

    /// <summary>Only the maker is known (<see cref="DeviceDescription.Maker"/>).</summary>
    Maker,
}

/// <summary>What is known about a device from its advertisements.</summary>
/// <param name="Maker">The maker's name, for <see cref="DeviceKind.Maker"/>; otherwise empty.</param>
public sealed record DeviceDescription(DeviceKind Kind, string Maker = "");

/// <summary>
/// Describes a device from one advertisement, without connecting (PLAN §3 I3): Apple's data types, well-known
/// services, then the maker's Bluetooth company ID.
/// </summary>
public static class DeviceDescriptions
{
    /// <summary>Makers by Bluetooth company ID (Bluetooth SIG Assigned Numbers), for the common ones.</summary>
    private static readonly Dictionary<ushort, string> Makers = new()
    {
        [0x0006] = "Microsoft",
        [0x004C] = "Apple",
        [0x0075] = "Samsung",
        [0x0087] = "Garmin",
        [0x009E] = "Bose",
        [0x00E0] = "Google",
        [0x012D] = "Sony",
        [0x0171] = "Amazon",
    };

    /// <summary>Services that tell the kind of device, by 16-bit UUID.</summary>
    private static readonly (ushort Service, DeviceKind Kind)[] Services =
    [
        (0xFE2C, DeviceKind.FastPair),
        (0xFEED, DeviceKind.Tile),
        (0xFEEC, DeviceKind.Tile),
        (0x180D, DeviceKind.HeartRate),
        (0x1812, DeviceKind.InputDevice),
    ];

    /// <summary>A 16-bit Bluetooth service UUID as a full UUID.</summary>
    public static Guid ServiceUuid(ushort service) => Guid.Parse($"0000{service:x4}-0000-1000-8000-00805f9b34fb");

    /// <summary>The device's kind, or null if the advertisement says nothing recognisable.</summary>
    public static DeviceDescription? Describe(this BleAdvertisement advertisement)
    {
        if (advertisement.ManufacturerData?.GetValueOrDefault(DeviceNaming.AppleCompanyId) is { } apple
            && AppleKind(apple) is { } appleKind)
            return new DeviceDescription(appleKind);

        if (advertisement.ServiceUuids is { } services)
            foreach (var (service, kind) in Services)
                if (services.Contains(ServiceUuid(service)))
                    return new DeviceDescription(kind);

        if (advertisement.ManufacturerData is { } makers)
            foreach (var company in makers.Keys)
                if (Makers.TryGetValue(company, out var maker))
                    return new DeviceDescription(DeviceKind.Maker, maker);

        return null;
    }

    /// <summary>
    /// The kind told by Apple's data, a list of (type, length, data) entries: the most telling type present wins
    /// (AirPods send Handoff too).
    /// </summary>
    private static DeviceKind? AppleKind(byte[] data)
    {
        var types = new HashSet<byte>();
        for (var i = 0; i + 1 < data.Length; i += 2 + data[i + 1])
            types.Add(data[i]);

        if (types.Contains(0x07))
            return DeviceKind.AppleAudio;
        if (types.Contains(0x12))
            return DeviceKind.FindMy;
        if (types.Contains(0x09))
            return DeviceKind.AppleAirPlay;
        if (types.Contains(0x10) || types.Contains(0x0C))
            return DeviceKind.AppleNearby;
        return null;
    }
}
