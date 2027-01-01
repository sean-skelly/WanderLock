namespace WanderLock.ViewModel;

/// <summary>
/// The notification at the start while no device is chosen. The app opens no window, and its name alone doesn't
/// say what it does, so this does, in the user's language, and says where to begin. With settings that need a newer version
/// of the app, it says that instead.
/// </summary>
public sealed record StartHint(string Title, string Message)
{
    /// <summary>The hint to show, or null if there is nothing to say.</summary>
    public static StartHint? For(IBleService ble, Settings settings, IStrings strings)
    {
        if (settings.IsFromNewerVersion)
            return new StartHint(strings[Text.SettingsNeedNewerVersion], strings[Text.SettingsNeedNewerVersionText]);
        return ble.GetMonitoredUuids().Count > 0
            ? null
            : new StartHint(strings[Text.RunningHintTitle],
                $"{strings[Text.AboutDescription]}\n{strings[Text.RunningHintText]}");
    }
}
