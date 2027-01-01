namespace WanderLock.ViewModel;

/// <summary>
/// The tray menu's When Back submenu: what the app does when the user returns, and which locks and devices that goes for.
/// An entry that would do nothing is grey and keeps its tick, so it counts again once it can do something.
/// </summary>
public sealed class WhenBackMenu(SettingsEditor settings, IStrings strings, IUnlockSupport unlockSupport, IPasswordStore passwords)
{
    private readonly SettingsEditor _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly IUnlockSupport _unlockSupport = unlockSupport ?? throw new ArgumentNullException(nameof(unlockSupport));
    private readonly IPasswordStore _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));

    /// <summary>Build the submenu from the current state.</summary>
    public TrayMenuItem Build()
    {
        var current = _settings.Current;
        var canUnlock = _unlockSupport is { IsInstalled: true, RequiresUpdate: false } && _passwords.HasPassword && !current.IsFromNewerVersion;
        // Which locks and devices count for waking the locked PC's display as well as for unlocking it.
        var opensLocks = current.WakeDisplayWhenBack || (canUnlock && current.UnlockWhenBack);
        return new TrayMenuItem(_strings[Text.WhenBack], children:
        [
            TrayMenuItem.Checkbox(_strings[Text.WakeDisplay], current.WakeDisplayWhenBack,
                () => _settings.Change(s => s.WakeDisplayWhenBack = !s.WakeDisplayWhenBack)),
            TrayMenuItem.Checkbox(_strings[UnlockText(current, canUnlock)], current.UnlockWhenBack,
                () => _settings.Change(s => s.UnlockWhenBack = !s.UnlockWhenBack), isEnabled: canUnlock, key: "unlock-pc"),
            TrayMenuItem.Separator("separator-which"),
            new TrayMenuItem(_strings[Text.OtherLockUnlock], isEnabled: opensLocks, children:
            [
                OtherLockChoice(OtherLockUnlock.AwayAndBack, _strings[Text.OtherLockAwayAndBack]),
                OtherLockChoice(OtherLockUnlock.ScreenWake, _strings[Text.OtherLockScreenWake]),
                OtherLockChoice(OtherLockUnlock.Never, _strings[Text.OtherLockNever]),
            ]),
            // A name can be copied, so a device followed by name only locks unless the user allows it (DECISIONS.md 16).
            TrayMenuItem.Checkbox(_strings[Text.UnlockWithNameDevices], current.UnlockWithDevicesFollowedByName,
                () => _settings.Change(s => s.UnlockWithDevicesFollowedByName = !s.UnlockWithDevicesFollowedByName),
                isEnabled: opensLocks, toolTip: _strings[Text.UnlockWithNameDevicesHelp]),
        ]);
    }

    /// <summary>Unlock the PC, with what it still depends on.</summary>
    private TextKey UnlockText(Settings current, bool canUnlock)
    {
        if (_unlockSupport.RequiresUpdate || current.IsFromNewerVersion)
            return Text.UnlockPcNeedsUpdate;
        if (!canUnlock) // until both parts of Setup are done
            return Text.UnlockPcNeedsSetup;
        // The app never unlocks behind a dark screen: without Wake the Display, someone has to turn it on.
        return current.UnlockWhenBack && !current.WakeDisplayWhenBack ? Text.UnlockPcOnceDisplayOn : Text.UnlockPc;
    }

    /// <summary>One choice of when a lock the app didn't make is undone (DECISIONS.md 15).</summary>
    private TrayMenuItem OtherLockChoice(OtherLockUnlock choice, string text) =>
        new(text, () => _settings.Change(s => s.OtherLockUnlock = choice), isChecked: _settings.Current.OtherLockUnlock == choice);
}
