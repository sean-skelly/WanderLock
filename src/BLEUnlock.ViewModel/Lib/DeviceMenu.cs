namespace BLEUnlock.ViewModel;

/// <summary>
/// The tray menu's Device submenu: the pairing hint, the devices nearby and the monitored ones, with how each is
/// named and described. Built by <see cref="TrayMenuViewModel"/>, which performs what the entries do.
/// </summary>
public sealed class DeviceMenu(IBleService ble, ISettingsService settings, IStrings strings)
{
    /// <summary>The most nearby devices listed, not counting monitored ones.</summary>
    public const int MaxListedDevices = 20;

    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly ISettingsService _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));

    /// <summary>Build the entries from the current state.</summary>
    /// <param name="setMonitoring">Starts (true) or stops monitoring the device clicked.</param>
    /// <param name="openBluetoothSettings">What the pairing hint does.</param>
    /// <param name="showDetails">Also show each device's address and ID, as macOS does while ⌥ is held.</param>
    public IReadOnlyList<TrayMenuItem> Build(Action<Guid, bool> setMonitoring, Action openBluetoothSettings, bool showDetails = false)
    {
        ArgumentNullException.ThrowIfNull(setMonitoring);
        ArgumentNullException.ThrowIfNull(openBluetoothSettings);

        var items = new List<TrayMenuItem>
        {
            // As on macOS: pairing is what lets a phone's rotating addresses be recognised (PLAN §4 Risk 4).
            new(_strings[Text.PairForMacHint], openBluetoothSettings),
            TrayMenuItem.Separator("separator-pair")
        };
        if (!_ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label(_strings.DescribeBluetoothError(_ble.LastBluetoothError), key: "bluetooth-error"));

        var monitored = _ble.GetMonitoredUuids();
        var nearby = _ble.GetNearbyDevices();
        var nearbyIds = nearby.Select(d => d.Uuid).ToHashSet();

        // Monitored devices that aren't nearby stay listed (checked) so they can be removed.
        foreach (var id in monitored.Where(id => !nearbyIds.Contains(id)).OrderBy(NameOf))
        {
            var label = WithDetails(NameOf(id), _ble.GetDeviceAddress(id), id, showDetails);
            items.Add(new TrayMenuItem($"{label} ({_strings[Text.NotDetected]})",
                () => setMonitoring(id, false), isChecked: true, key: KeyOf(id), isListEntry: true));
        }

        // Weak devices are left out, as macOS does below its minimum RSSI, and so are those past the limit; monitored
        // ones always stay listed, so they can be removed.
        var minimum = _settings.Settings.MinimumRssi;
        var others = nearby.Where(d => !monitored.Contains(d.Uuid) && (minimum is not { } min || d.Rssi >= min))
            .Take(MaxListedDevices).Select(d => d.Uuid).ToHashSet();

        foreach (var device in nearby.Where(d => monitored.Contains(d.Uuid) || others.Contains(d.Uuid)))
        {
            var id = device.Uuid;
            var isMonitored = monitored.Contains(id);
            items.Add(new TrayMenuItem($"{LabelOf(device, showDetails)}  {device.Rssi} dBm", () => setMonitoring(id, !isMonitored),
                isChecked: isMonitored, key: KeyOf(id), isListEntry: true, isDimmed: !device.HasStableAddress));
        }

        if (nearby.Count == 0 && _ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label(_strings[Text.Scanning]));
        return items;
    }

    /// <summary>The name a device was heard under, else its address, else the start of its ID.</summary>
    public static string NameOf(Guid id, IDeviceDirectory devices, IStrings strings) =>
        devices.GetDeviceName(id) ?? strings.Format(Text.DeviceUnnamed, id.ToString()[..8]);

    private string NameOf(Guid id) => NameOf(id, _ble, _strings);

    private static string KeyOf(Guid id) => $"device:{id}";

    private string LabelOf(Device device, bool showDetails)
    {
        var id = device.Uuid;
        var name = AppleModelNames.Describe(device.Model) is { Length: > 0 } model ? $"{device.Name} ({model})" : device.Name;
        var label = !string.IsNullOrWhiteSpace(device.Name) ? WithDetails(name, device.Address, id, showDetails)
            : device.Description is { } description ? WithDetails(Describe(description, device.Address), device.Address, id, showDetails)
            : WithDetails(device.Address, address: null, id, showDetails);
        // Grey alone reads as "disabled": say why (ticking one follows it by name, PLAN §4 Risk 4 step 4).
        return device.HasStableAddress ? label : label + " · " + _strings[Text.ChangingAddress];
    }

    /// <summary>
    /// "Apple iPhone, iPad or Mac (…44:01)": what a device without a name is, and the end of its address to tell
    /// similar ones apart.
    /// </summary>
    private string Describe(DeviceDescription description, string address)
    {
#pragma warning disable IDE0055 // aligned by hand
        var kind = description.Kind switch
        {
            DeviceKind.AppleNearby  => _strings[Text.DeviceKindAppleNearby],
            DeviceKind.AppleAudio   => _strings[Text.DeviceKindAppleAudio],
            DeviceKind.AppleAirPlay => _strings[Text.DeviceKindAppleAirplay],
            DeviceKind.FindMy       => _strings[Text.DeviceKindFindMy],
            DeviceKind.FastPair     => _strings[Text.DeviceKindFastPair],
            DeviceKind.Tile         => _strings[Text.DeviceKindTile],
            DeviceKind.HeartRate    => _strings[Text.DeviceKindHeartRate],
            DeviceKind.InputDevice  => _strings[Text.DeviceKindInput],
            _                       => _strings.Format(Text.DeviceKindMaker, description.Maker),
        };
#pragma warning restore IDE0055
        return address.Length >= 5 ? $"{kind} (…{address[^5..]})" : kind;
    }

    // "Name (AA:BB:CC:DD:EE:FF) (id)" with details, else the name alone; the address is left out when it is the name.
    private static string WithDetails(string name, string? address, Guid id, bool showDetails)
    {
        if (!showDetails)
            return name;
        return address is null || address == name ? $"{name} ({id})" : $"{name} ({address}) ({id})";
    }
}
