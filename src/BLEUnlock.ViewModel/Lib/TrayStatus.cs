namespace BLEUnlock.ViewModel;

/// <summary>
/// What the tray icon shows.
/// </summary>
public enum TrayIconState
{
    /// <summary>No device monitored.</summary>
    Idle,
    /// <summary>Monitoring, and the user counts as present.</summary>
    Present,
    /// <summary>Monitoring, and the user counts as away (locked, or would lock in a dry run).</summary>
    Away,
    /// <summary>Monitoring is suspended: system asleep or Bluetooth unavailable.</summary>
    Paused,
}

/// <summary>
/// The tray icon's state and tooltip, and the status line at the top of its menu: the monitored devices, their signal
/// and whether they count as present. Every property is worked out from the current state when read.
/// </summary>
public sealed class TrayStatus(IBleService ble, ProximityMonitor monitor, IStrings strings)
{
    /// <summary>Windows limits a tray tooltip to 127 characters.</summary>
    public const int MaxToolTipLength = 127;

    private readonly IBleService _ble = ble ?? throw new ArgumentNullException(nameof(ble));
    private readonly ProximityMonitor _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));

    /// <summary>
    /// The first menu line (macOS monitor status item): monitored device(s), signal and presence.
    /// </summary>
    public string Line
    {
        get
        {
            if (!_ble.IsBluetoothAvailable)
                return _strings.DescribeBluetoothError(_ble.LastBluetoothError);

            var monitored = _ble.GetMonitoredUuids();
            if (monitored.Count == 0)
                return _strings[Text.DeviceNotSet];

            var nearby = _ble.GetNearbyDevices().ToDictionary(d => d.Uuid);
            var presence = PresenceSuffix();

            if (monitored.Count == 1)
            {
                var id = monitored.Single();
                var name = DeviceMenu.NameOf(id, _ble, _strings);
                return nearby.TryGetValue(id, out var device)
                    ? _strings.Format(Text.MonitorStatusDeviceDetected, name, device.Rssi, presence)
                    : _strings.Format(Text.MonitorStatusDeviceNotDetected, name, _strings[Text.NotDetected]) + presence;
            }

            var detected = monitored.Where(nearby.ContainsKey).Select(id => nearby[id].Rssi).ToList();
            return detected.Count == 0
                ? _strings.Format(Text.MonitorStatusNotDetected, 0, monitored.Count) + presence
                : _strings.Format(Text.MonitorStatusStrongestDetected, detected.Count, monitored.Count, detected.Max()) + presence;
        }
    }

    public string ToolTip
    {
        get
        {
            var text = $"{AppInfo.Name}\n{Line}";
            return text.Length <= MaxToolTipLength ? text : text[..(MaxToolTipLength - 1)] + "…";
        }
    }

    public TrayIconState IconState =>
        !_ble.IsBluetoothAvailable || _monitor.IsSuspended ? TrayIconState.Paused
        : _ble.GetMonitoredUuids().Count == 0 ? TrayIconState.Idle
        : _monitor.ShouldLock ? TrayIconState.Away
        : NotSeenSinceWake ? TrayIconState.Paused
        : TrayIconState.Present;

    /// <summary>After a wake, nothing yet counts as close and a device hasn't been seen: its presence is unknown.</summary>
    private bool NotSeenSinceWake => !_monitor.Presence && _monitor.HasUnseenDevices;

    private string PresenceSuffix() =>
        _monitor.MonitoredDevices.Count == 0 ? ""
        : _monitor.IsSuspended ? " · " + _strings[Text.PresencePaused]
        : _monitor.ShouldLock ? " · " + _strings[Text.PresenceAway]
        : _monitor.Presence ? " · " + _strings[Text.PresencePresent]
        : NotSeenSinceWake ? " · " + _strings[Text.PresenceNotSeenSinceWake]
        : " · " + _strings[Text.PresenceNotAll];
}
