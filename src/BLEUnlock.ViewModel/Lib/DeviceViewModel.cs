namespace BLEUnlock.ViewModel;

/// <summary>
/// Starting and stopping monitoring of a device, for the tray menu's Devices list, and following a device with
/// changing addresses by its name.
/// </summary>
/// <remarks>
/// The settings own the set of monitored devices: it is changed only there, and <see cref="SettingsBinding"/> hands it to
/// Bluetooth.
/// </remarks>
/// <param name="toasts">Reports the result of following a device by name, which ends after the menu has closed.</param>
/// <param name="log">Told that result too, without the name.</param>
public class DeviceViewModel(IBleService bleService, IStrings strings, ISettingsService settingsService,
    IToastNotifier toasts, ILog log)
{
    private readonly IBleService _bleService = bleService ?? throw new ArgumentNullException(nameof(bleService));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly ISettingsService _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
    private readonly IToastNotifier _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary>
    /// The outcome of the latest start ("Monitoring …") or name read, shown as a notification after a name read;
    /// empty before either, and after a device is stopped.
    /// </summary>
    public string StatusText { get; private set; } = string.Empty;

    /// <summary>The tag of the notification reporting the result of following a device by name.</summary>
    public const string FollowTag = "follow";

    /// <summary>The name read started by the last <see cref="SetMonitoring"/> of a rotating device (tests wait for it).</summary>
    public Task Following { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Start or stop monitoring a device and save the change: the tray menu's Devices list. False if it
    /// couldn't be saved; it still applies until the app closes.
    /// </summary>
    /// <param name="error">Why it couldn't be saved, or empty.</param>
    /// <remarks>
    /// A device advertising from rotating addresses (listed in grey) is followed by the name it gives instead
    /// (<see cref="FollowByNameAsync"/>, PLAN §4 Risk 4 step 4); stopping a followed device stops following it.
    /// </remarks>
    public bool SetMonitoring(Guid id, bool monitor, out string error)
    {
        if (monitor && IsRotating(id))
        {
            Following = FollowByNameAsync(id);
            error = "";
            return true;
        }

        var name = _bleService.GetDeviceName(id) ?? id.ToString();
        StatusText = monitor ? _strings.Format(Text.MonitoringDevice, name) : string.Empty;

        var saved = TrySave(() => _settingsService.Change(settings =>
        {
            if (monitor)
            {
                settings.MonitoredDevices.Add(id);
                return;
            }
            settings.MonitoredDevices.Remove(id);
            if (FollowedNameOf(id) is { } followedName)
                settings.Unfollow(followedName);
        }), out error);
        if (!saved && monitor)
            StatusText = _strings.Format(Text.CouldNotSave, StatusText, error);

        return saved;
    }

    /// <summary>
    /// Follow a device with rotating addresses by the name it gives: read it over a brief connection; a name of
    /// its own is saved and monitored, a default name ("iPhone": the phone isn't paired with this PC) or a failed
    /// read is reported, as a notification.
    /// </summary>
    public async Task FollowByNameAsync(Guid id)
    {
        var label = _bleService.GetDeviceName(id) ?? id.ToString();

        var found = await _bleService.ReadDeviceNameAsync(id);
        if (found is null)
        {
            _log.Info($"Following a device by name: not possible, its name couldn't be read");
            Report(_strings.Format(Text.DeviceNameUnreadable, label));
            return;
        }
        if (DeviceNaming.IsDefaultName(found.Name))
        {
            _log.Info($"Following a device by name: not possible, it only gives a default name");
            Report(_strings.Format(Text.DeviceNameDefault, found.Name));
            return;
        }

        var before = _settingsService.Settings.FollowedDevices.FirstOrDefault(f => f.Name == found.Name);
        if (!TrySave(() => _settingsService.Change(s => s.Follow(found.Name, found.CompanyId, found.Model)), out var error))
        {
            // Saving applies the change before writing the file: take it back, or a device nobody monitors would be
            // followed for the rest of the session and written by the next save that works.
            TrySave(() => _settingsService.Change(s =>
            {
                s.Unfollow(found.Name);
                if (before is not null)
                    s.FollowedDevices.Add(before);
            }), out _); // still can't be saved, but it applies
            _log.Info($"Following a device by name: not possible, the settings couldn't be saved");
            Report(_strings.Format(Text.CouldNotSave, label, error));
            return;
        }
        _log.Info($"Following a device by name: started");
        if (SetMonitoring(DeviceIdentity.IdForName(found.Name), true, out _)
            && AppleModelNames.Describe(found.Model) is { Length: > 0 } model)
            StatusText = _strings.Format(Text.MonitoringDevice, $"{found.Name} ({model})");
        _toasts.Show(FollowTag, AppInfo.Name, StatusText);
    }

    private void Report(string message)
    {
        StatusText = message;
        _toasts.Show(FollowTag, AppInfo.Name, message);
    }

    /// <summary>A nearby device heard from rotating addresses that aren't recognised.</summary>
    private bool IsRotating(Guid id) =>
        _bleService.GetNearbyDevices().FirstOrDefault(d => d.Uuid == id) is { HasStableAddress: false };

    /// <summary>The name a device is followed by, if this ID is a followed device's.</summary>
    private string? FollowedNameOf(Guid id) =>
        _settingsService.Settings.FollowedDevices.FirstOrDefault(f => f.Id == id)?.Name;

    /// <summary>Run a save; false, with the error's message, if the file couldn't be written.</summary>
    private static bool TrySave(Action save, out string error)
    {
        try
        {
            save();
            error = "";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }
}
