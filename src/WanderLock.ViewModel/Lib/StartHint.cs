namespace WanderLock.ViewModel;

/// <summary>
/// The notification at the start while no device is chosen. The app opens no window, and its name alone doesn't
/// say what it does, so this does, in the user's language, and says where to begin.
/// </summary>
public sealed record StartHint(string Title, string Message)
{
    /// <summary>The hint to show, or null once a device is monitored.</summary>
    public static StartHint? For(IBleService ble, IStrings strings) => ble.GetMonitoredUuids().Count > 0
        ? null
        : new StartHint(strings[Text.RunningHintTitle],
            $"{strings[Text.AboutDescription]}\n{strings[Text.RunningHintText]}");
}
