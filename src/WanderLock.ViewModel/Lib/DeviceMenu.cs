namespace WanderLock.ViewModel;

/// <summary>
/// The tray menu's Devices submenu: the pairing hint, the devices nearby and the monitored ones, with how each is
/// named and described, and the weakest signal listed.
/// </summary>
public sealed class DeviceMenu(IBleService ble, ProximityMonitor monitor, DeviceViewModel devices, NearbyIdentifier identifier, SettingsEditor settings,
    IStrings strings, ITrayHost host)
{
    /// <summary>The most nearby devices listed, not counting monitored ones.</summary>
    public const int MaxListedDevices = 20;

    private static readonly int[] MinimumLevels = [.. Enumerable.Range(0, 12).Select(i => -40 - 5 * i)];

    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly DeviceViewModel _devices = devices ?? throw new ArgumentNullException(nameof(devices));
    private readonly NearbyIdentifier _identifier = identifier ?? throw new ArgumentNullException(nameof(identifier));
    private readonly SettingsEditor _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Build the submenu from the current state.</summary>
    /// <param name="showDetails">Also show each device's address and ID, as macOS does while ⌥ is held.</param>
    public TrayMenuItem Build(bool showDetails = false) => new(_strings[Text.Devices], children: Entries(showDetails));

    private List<TrayMenuItem> Entries(bool showDetails)
    {
        var items = new List<TrayMenuItem>
        {
            // As on macOS: pairing is what lets a phone's rotating addresses be recognised (DECISIONS.md 20).
            new(_strings[Text.PairForMacHint], _host.OpenBluetoothSettings),
            TrayMenuItem.Separator("separator-pair")
        };
        if (!_ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label(_strings.DescribeBluetoothError(_ble.LastBluetoothError), key: "bluetooth-error"));

        _ble.ListenToAllForNow(); // the menu is open, and builds this again every second
        var monitored = _ble.GetMonitoredUuids();
        var nearby = _ble.GetNearbyDevices();
        var nearbyIds = nearby.Select(d => d.Uuid).ToHashSet();

        // Monitored devices that aren't nearby stay listed (checked) so they can be removed.
        foreach (var id in monitored.Where(id => !nearbyIds.Contains(id)).OrderBy(NameOf))
        {
            var label = WithDetails(NameOf(id), _ble.GetDeviceAddress(id), id, showDetails);
            items.Add(new TrayMenuItem($"{label} ({_strings[Text.NotDetected]})",
                () => SetMonitoring(id, false), isChecked: true, key: KeyOf(id), isListEntry: true));
        }

        // Weak devices are left out, as macOS does below its minimum RSSI, and so are those past the limit; monitored
        // ones always stay listed, so they can be removed. Extra signals of Apple devices are no use for locking.
        var minimum = _settings.Current.MinimumRssi;
        var monitoredNames = nearby.Where(d => monitored.Contains(d.Uuid)).Select(d => d.Name).ToHashSet();
        var others = nearby.Where(d => !monitored.Contains(d.Uuid) && !d.IsExtraSignal && (minimum is not { } min || d.Rssi >= min))
            .Where(d => !IsOneOfSeveralAddresses(d) || !monitoredNames.Contains(d.Name))
            .DistinctBy(EntryKeyOf) // strongest first, so that one is kept
            .Take(MaxListedDevices).Select(d => d.Uuid).ToHashSet();

        foreach (var device in nearby.Where(d => monitored.Contains(d.Uuid) || others.Contains(d.Uuid)))
        {
            var id = device.Uuid;
            var isMonitored = monitored.Contains(id);
            var label = LabelOf(device, showDetails);
            var text = isMonitored && TrayStatus.IsSilent(id, _monitor) ? $"{label} ({_strings[Text.NotDetected]})" : $"{label}  {device.Rssi} dBm";
            items.Add(new TrayMenuItem(text, () => SetMonitoring(id, !isMonitored),
                isChecked: isMonitored, key: isMonitored ? KeyOf(id) : EntryKeyOf(device), isListEntry: true, isDimmed: !device.HasStableAddress));
        }

        if (nearby.Count == 0 && _ble.IsBluetoothAvailable)
            items.Add(TrayMenuItem.Label(_strings[Text.Scanning]));

        items.Add(TrayMenuItem.Separator("separator-minimum"));
        items.Add(Identify(minimum));
        items.Add(MinimumRssi(minimum));
        return items;
    }

    /// <summary>
    /// An identified device whose address changes: it may send from several at once (a Mac does), so those that give
    /// the same name and model share an entry. The name is also how such a device is followed.
    /// </summary>
    private static bool IsOneOfSeveralAddresses(Device device) => device is { IsIdentified: true, HasStableAddress: false };

    private static string EntryKeyOf(Device device) =>
        IsOneOfSeveralAddresses(device) ? $"identified:{device.Name}|{device.Model}" : KeyOf(device.Uuid);

    /// <summary>Ask the devices that need it who they are, once; while that runs, its progress and a way to stop.</summary>
    private TrayMenuItem Identify(int? minimum) => _identifier.IsRunning
        ? new(_strings.Format(Text.StopIdentifying, _identifier.Position, _identifier.Total), _identifier.Stop,
            key: "identify", staysOpen: true)
        : new(_strings[Text.IdentifyNearby], () => _identifier.Start(minimum), isEnabled: _identifier.CanStart(minimum),
            key: "identify", staysOpen: true);

    private void SetMonitoring(Guid id, bool monitor)
    {
        _devices.SetMonitoring(id, monitor, out var error);
        _settings.Report(error);
    }

    private TrayMenuItem MinimumRssi(int? minimum) =>
        new(_strings.Format(Text.MinimumRssi, minimum is { } level ? $"{level} dBm" : _strings[Text.NoMinimum]), key: "minimum-rssi", children:
        [
            new TrayMenuItem(_strings[Text.NoMinimum], () => _settings.Change(s => s.MinimumRssi = null), isChecked: minimum is null),
            .. MinimumLevels.Select(choice => new TrayMenuItem($"{choice} dBm", () => _settings.Change(s => s.MinimumRssi = choice),
                isChecked: minimum == choice)),
        ]);

    /// <summary>The name a device was heard under, else its address, else the start of its ID.</summary>
    public static string NameOf(Guid id, IDeviceDirectory devices, IStrings strings) =>
        devices.GetDeviceName(id) ?? strings.Format(Text.DeviceUnnamed, StartOf(id));

    private string NameOf(Guid id) => NameOf(id, _ble, _strings);

    private static string StartOf(Guid id) => id.ToString()[..8];

    private static string KeyOf(Guid id) => $"device:{id}";

    private string LabelOf(Device device, bool showDetails)
    {
        var id = device.Uuid;
        var name = AppleModelNames.NameWithModel(device.Name, device.Model);
        var label = !string.IsNullOrWhiteSpace(device.Name) ? WithDetails(name, device.Address, id, showDetails)
            : device.Description is { } description ? WithDetails(Describe(description, device), device.Address, id, showDetails)
            : WithDetails(NameOf(id), device.Address, id, showDetails);
        // Grey alone reads as "disabled": say why (ticking one follows it by name, DECISIONS.md 20).
        return device.HasStableAddress ? label : label + " · " + _strings[Text.ChangingAddress];
    }

    /// <summary>
    /// "Apple iPhone, iPad or Mac (…44:01)": what a device without a name is, and the end of its address, or the start
    /// of its ID if the system hides that, to tell similar ones apart.
    /// </summary>
    private string Describe(DeviceDescription description, Device device)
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
            DeviceKind.WindowsPc    => _strings[Text.DeviceKindWindowsPc],
            DeviceKind.Product      => description.Name,
            _                       => _strings.Format(Text.DeviceKindMaker, description.Name),
        };
#pragma warning restore IDE0055
        return $"{kind} ({(device.Address.Length >= 5 ? $"…{device.Address[^5..]}" : StartOf(device.Uuid))})";
    }

    // "Name (AA:BB:CC:DD:EE:FF) (id)" with details, else the name alone; the address is left out when it is the name
    // or not known.
    private static string WithDetails(string name, string? address, Guid id, bool showDetails)
    {
        if (!showDetails)
            return name;
        return string.IsNullOrEmpty(address) || address == name ? $"{name} ({id})" : $"{name} ({address}) ({id})";
    }
}
