namespace BLEUnlock.ViewModel;

/// <summary>
/// The tray menu's Setup submenu, for what is done once: starting with Windows, unlock support, the password, how much
/// is logged, updates.
/// </summary>
public sealed class SetupMenu(SettingsEditor settings, IStrings strings, ILaunchAtLogin launchAtLogin, IUnlockSupport unlockSupport,
    UpdateChecker updates, ITrayHost host)
{
    private readonly SettingsEditor _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly ILaunchAtLogin _launchAtLogin = launchAtLogin ?? throw new ArgumentNullException(nameof(launchAtLogin));
    private readonly IUnlockSupport _unlockSupport = unlockSupport ?? throw new ArgumentNullException(nameof(unlockSupport));
    private readonly UpdateChecker _updates = updates ?? throw new ArgumentNullException(nameof(updates));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Build the submenu from the current state.</summary>
    public TrayMenuItem Build() => new(_strings[Text.Setup], children:
    [
        new TrayMenuItem(_strings[Text.StartWithWindows],
            () => _settings.Try(() => _launchAtLogin.SetEnabled(!_launchAtLogin.IsEnabled)), isChecked: _launchAtLogin.IsEnabled),
        TrayMenuItem.Separator("separator-unlock"),
        .. UnlockSupportEntries(),
        new TrayMenuItem(_strings[Text.SetPassword], _host.ShowSetPassword),
        TrayMenuItem.Separator("separator-log"),
        LogDetailChoices(),
        .. UpdateEntries(),
    ]);

    private IEnumerable<TrayMenuItem> UnlockSupportEntries()
    {
        if (!_unlockSupport.IsInstalled)
        {
            yield return new TrayMenuItem(_strings[Text.InstallUnlockSupport], _host.InstallUnlockSupport);
            yield break;
        }
        // Installed by an older copy of the app: installing again puts this copy's plug-in in its place.
        if (_unlockSupport.NeedsUpdate)
            yield return new TrayMenuItem(_strings[Text.UpdateUnlockSupport], _host.InstallUnlockSupport);
        yield return new TrayMenuItem(_strings[Text.RemoveUnlockSupport], _host.RemoveUnlockSupport);
    }

    /// <summary>How much goes into the log files; the About window opens their folder.</summary>
    private TrayMenuItem LogDetailChoices()
    {
        var current = _settings.Current.LogDetail;
        return new TrayMenuItem(_strings.Format(Text.LogDetail, _strings[NameOf(current)]), key: "log-detail", children:
        [
            .. Enum.GetValues<LogDetail>().Select(detail => new TrayMenuItem(_strings[NameOf(detail)],
                () => _settings.Change(s => s.LogDetail = detail), isChecked: detail == current)),
        ]);
    }

    private static TextKey NameOf(LogDetail detail) => detail switch
    {
        LogDetail.Off => Text.LogOff,
        LogDetail.Detailed => Text.LogDetailed,
        _ => Text.LogNormal,
    };

    private IEnumerable<TrayMenuItem> UpdateEntries()
    {
        if (!_updates.IsEnabled)
            yield break;
        yield return TrayMenuItem.Separator("separator-updates");
        yield return new TrayMenuItem(_updates.PendingUpdate is null ? _strings[Text.Updates] : _strings[Text.UpdatesAvailable],
            key: "updates", children:
            [
                new TrayMenuItem(_strings[Text.AutomaticallyCheckForUpdates],
                    () => _settings.Change(s => s.AutoCheckUpdates = !s.AutoCheckUpdates), isChecked: _settings.Current.AutoCheckUpdates),
                new TrayMenuItem(_strings[Text.CheckForUpdates], () => _ = CheckForUpdatesAsync()),
            ]);
    }

    /// <summary>
    /// Check for Updates… (macOS <c>checkForUpdates</c>): always asks GitHub, then shows the result.
    /// </summary>
    private async Task CheckForUpdatesAsync()
    {
        UpdateCheckResult result;
        try
        {
            result = await _updates.CheckNowAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The check worked but its result couldn't be saved.
            result = new UpdateCheckResult(UpdateCheckStatus.Failed, Error: ex.Message);
        }
        _host.ShowUpdateResult(result);
    }
}
