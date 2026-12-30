namespace WanderLock.ViewModel;

/// <summary>The tray menu's When Away submenu: what the app does when the user walks away.</summary>
public sealed class WhenAwayMenu(SettingsEditor settings, IStrings strings)
{
    private static readonly int[] InUseSeconds = [5, 10, 15, 30, 60];

    private readonly SettingsEditor _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));

    /// <summary>Build the submenu from the current settings.</summary>
    public TrayMenuItem Build()
    {
        var current = _settings.Current;
        return new TrayMenuItem(_strings[Text.WhenAway], children:
        [
            TrayMenuItem.Checkbox(_strings[Text.WhenAwayLock], current.LockWhenAway,
                () => _settings.Change(s => s.LockWhenAway = !s.LockWhenAway)),
            TrayMenuItem.Checkbox(_strings[Text.TurnOffDisplay], current.TurnOffDisplayWhenAway,
                () => _settings.Change(s => s.TurnOffDisplayWhenAway = !s.TurnOffDisplayWhenAway)),
            TrayMenuItem.Checkbox(_strings[Text.PauseMedia], current.PauseMediaWhileLocked,
                () => _settings.Change(s => s.PauseMediaWhileLocked = !s.PauseMediaWhileLocked)),
            TrayMenuItem.Checkbox(_strings[Text.ShowNotification], current.NotifyOnLock,
                () => _settings.Change(s => s.NotifyOnLock = !s.NotifyOnLock)),
            TrayMenuItem.Separator("separator-in-use"),
            PreventLockingWhileInUse(),
        ]);
    }

    private TrayMenuItem PreventLockingWhileInUse()
    {
        var current = _settings.Current;
        var chosen = current.PreventLockWhileInUse ? _strings.Duration(current.InUseFor / 1000) : _strings[Text.Off];
        return new TrayMenuItem(_strings.Format(Text.PreventLockWhilePcActive, chosen), key: "in-use", children:
        [
            new TrayMenuItem(_strings[Text.Off], () => _settings.Change(s => s.PreventLockWhileInUse = false),
                isChecked: !current.PreventLockWhileInUse),
            .. InUseSeconds.Select(seconds => new TrayMenuItem(_strings.Duration(seconds),
                () => _settings.Change(s => (s.InUseFor, s.PreventLockWhileInUse) = (seconds * 1000, true)),
                isChecked: current.PreventLockWhileInUse && current.InUseFor == seconds * 1000)),
        ]);
    }
}
// Temporary: shows the changelog check, removed again before the merge
