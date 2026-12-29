namespace BLEUnlock.ViewModel;

/// <summary>
/// The tray icon's menu and status, modelled on the macOS menu bar menu (AppDelegate.constructMenu) but grouped by what
/// each entry decides (PLAN §6 decision 17). This puts the parts in order; each submenu is built by its own class.
/// Framework-neutral: the WinForms view rebuilds its menu from <see cref="BuildMenu"/> each time it opens.
/// </summary>
public sealed class TrayMenuViewModel
{
    private readonly AutomationViewModel _automation;
    private readonly ITrayHost _host;
    private readonly IStrings _strings;
    private readonly SettingsEditor _settings;
    private readonly DeviceMenu _deviceMenu;
    private readonly SignalMenu _signalMenu;
    private readonly WhenAwayMenu _whenAwayMenu;
    private readonly WhenBackMenu _whenBackMenu;
    private readonly SetupMenu _setupMenu;

    public TrayMenuViewModel(IBleService ble, DeviceViewModel devices, NearbyIdentifier identifier, ISettingsService settings,
        ProximityMonitor monitor, AutomationViewModel automation, ILaunchAtLogin launchAtLogin, ITrayHost host, IStrings strings, UpdateChecker updates,
        IUnlockSupport unlockSupport, IPasswordStore passwords)
    {
        _automation = automation ?? throw new ArgumentNullException(nameof(automation));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        Status = new TrayStatus(ble, monitor, strings);
        _settings = new SettingsEditor(settings);
        _deviceMenu = new DeviceMenu(ble, devices, identifier, _settings, strings, host);
        _signalMenu = new SignalMenu(ble, _settings, strings);
        _whenAwayMenu = new WhenAwayMenu(_settings, strings);
        _whenBackMenu = new WhenBackMenu(_settings, strings, unlockSupport, passwords);
        _setupMenu = new SetupMenu(_settings, strings, launchAtLogin, unlockSupport, updates, host);
    }

    /// <summary>The first menu line, and the icon's state and tooltip.</summary>
    public TrayStatus Status { get; }

    /// <summary>
    /// While set (the view sets it while Shift is held), device entries also show their address and ID, as
    /// macOS does while ⌥ is held.
    /// </summary>
    public bool ShowDeviceDetails { get; set; }

    /// <summary>
    /// Build the menu from the current state. Call each time the menu opens.
    /// </summary>
    public IReadOnlyList<TrayMenuItem> BuildMenu() =>
    [
        .. StatusLines(),
        TrayMenuItem.Separator("separator-devices"),
        _deviceMenu.Build(ShowDeviceDetails),
        TrayMenuItem.Separator("separator-signal"),
        .. _signalMenu.Build(),
        TrayMenuItem.Separator("separator-actions"),
        _whenAwayMenu.Build(),
        _whenBackMenu.Build(),
        TrayMenuItem.Separator("separator-app"),
        _setupMenu.Build(),
        new TrayMenuItem(_strings[Text.About], _host.ShowAbout),
        new TrayMenuItem(_strings[Text.Quit], _host.Quit),
    ];

    private IEnumerable<TrayMenuItem> StatusLines()
    {
        yield return TrayMenuItem.Label(Status.Line, key: "status");
        if (_automation.IsDryRun)
            yield return TrayMenuItem.Label(_strings[Text.DryRunLabel]);
        // Why it last locked, kept after the return; then what happened since ("Would unlock the PC" in a dry run).
        if (!string.IsNullOrEmpty(_automation.LastLockText))
            yield return TrayMenuItem.Label(_automation.LastLockText, key: "last-lock");
        if (!string.IsNullOrEmpty(_automation.LastActionText) && !_automation.LastActionIsLock)
            yield return TrayMenuItem.Label(_automation.LastActionText, key: "last-action");
        if (_settings.Error.Length > 0)
            yield return TrayMenuItem.Label(_strings.Format(Text.SaveFailed, _settings.Error), key: "save-error");
    }
}
