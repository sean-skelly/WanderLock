namespace WanderLock.ViewModel;

/// <summary>
/// The tray menu's Setup submenu, for what is done once: starting with Windows, the user's own script, unlock support,
/// the password, how much is logged and what happened last, updates.
/// </summary>
public sealed class SetupMenu(SettingsEditor settings, AutomationViewModel automation, IStrings strings, ILaunchAtLogin launchAtLogin, IUnlockSupport unlockSupport,
    IPasswordStore passwords, UpdateChecker updates, RequestedUpdateCheck updateCheck, UnlockSupportUpdate supportUpdate, ITrayHost host)
{
    private readonly SettingsEditor _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly AutomationViewModel _automation = automation ?? throw new ArgumentNullException(nameof(automation));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly ILaunchAtLogin _launchAtLogin = launchAtLogin ?? throw new ArgumentNullException(nameof(launchAtLogin));
    private readonly IUnlockSupport _unlockSupport = unlockSupport ?? throw new ArgumentNullException(nameof(unlockSupport));
    private readonly IPasswordStore _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
    private readonly UpdateChecker _updates = updates ?? throw new ArgumentNullException(nameof(updates));
    private readonly RequestedUpdateCheck _updateCheck = updateCheck ?? throw new ArgumentNullException(nameof(updateCheck));
    private readonly UnlockSupportUpdate _supportUpdate = supportUpdate ?? throw new ArgumentNullException(nameof(supportUpdate));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Build the submenu from the current state.</summary>
    public TrayMenuItem Build() => new(_strings[Text.Setup], children:
    [
        new TrayMenuItem(_strings[Text.StartWithWindows],
            () => _settings.Try(() => _launchAtLogin.SetEnabled(!_launchAtLogin.IsEnabled)), isChecked: _launchAtLogin.IsEnabled),
        new TrayMenuItem(_strings[Text.EditEventActions], _host.EditEventActions),
        TrayMenuItem.Separator("separator-unlock"),
        .. UnlockSupportEntries(),
        TrayMenuItem.Separator("separator-log"),
        LogDetailChoices(),
        .. WhatHappenedLast(),
        .. UpdateEntries(),
    ]);

    private IEnumerable<TrayMenuItem> UnlockSupportEntries()
    {
        var isInstalled = _unlockSupport.IsInstalled;
        if (!isInstalled)
            yield return new TrayMenuItem(_strings[Text.InstallUnlockSupport], _host.InstallUnlockSupport);
        // Installing again puts this copy's plug-in in place of the installed one.
        else if (_supportUpdate.IsOffered)
            yield return new TrayMenuItem(_strings[Text.UpdateUnlockSupport], _supportUpdate.Run);

        // Without the plug-in a password can be left behind: a development build's registration ends at a restart.
        if (isInstalled || _passwords.HasPassword)
            yield return new TrayMenuItem(_strings[Text.RemoveUnlockSupport], _host.RemoveUnlockSupport);

        // Only the plug-in can use a password, and installing it asks for one too. The dialog also removes it.
        // While the app can't work with the installed plug-in, updating it comes first.
        if (isInstalled && !_unlockSupport.RequiresUpdate)
            yield return new TrayMenuItem(_strings[Text.SetPassword], _host.ShowSetPassword);
    }

    /// <summary>
    /// When and why the PC was last locked, kept after the return; when the app last unlocked it; and the latest action if
    /// it was neither. For information only.
    /// </summary>
    private IEnumerable<TrayMenuItem> WhatHappenedLast()
    {
        if (_automation.LastLockText.Length > 0)
            yield return TrayMenuItem.Label(_automation.LastLockText, key: "last-lock");
        if (_automation.LastUnlockText.Length > 0)
            yield return TrayMenuItem.Label(_automation.LastUnlockText, key: "last-unlock");
        if (_automation.LastActionText.Length > 0 && !_automation.LastActionHasItsOwnLine)
            yield return TrayMenuItem.Label(_automation.LastActionText, key: "last-action");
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
        LogDetail.Off => Text.Off,
        LogDetail.Detailed => Text.LogDetailed,
        _ => Text.LogNormal,
    };

    private IEnumerable<TrayMenuItem> UpdateEntries()
    {
        if (!_updates.IsEnabled)
            yield break;
        yield return TrayMenuItem.Separator("separator-updates");
        yield return new TrayMenuItem(_strings[NameOfUpdates()],
            key: "updates", children:
            [
                new TrayMenuItem(_strings[Text.AutomaticallyCheckForUpdates],
                    () => _settings.Change(s => s.CheckForUpdatesAutomatically = !s.CheckForUpdatesAutomatically),
                    isChecked: _settings.Current.CheckForUpdatesAutomatically),
                new TrayMenuItem(_strings[Text.CheckForUpdates], () => _ = _updateCheck.RunAsync()),
            ]);
    }

    /// <summary>The submenu's name, which says whether an automatic check found an update.</summary>
    private TextKey NameOfUpdates() => _updates switch
    {
        { PendingUpdateIsImportant: true } => Text.UpdatesImportant,
        { PendingUpdate: not null } => Text.UpdatesAvailable,
        _ => Text.Updates,
    };
}
