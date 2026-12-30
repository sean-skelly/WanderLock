namespace WanderLock.ViewModel;

/// <summary>
/// Changes settings for the tray menu's entries, and remembers why the last change could not be saved, which the menu
/// shows until one works. Shared by the parts of the menu.
/// </summary>
public sealed class SettingsEditor(ISettingsService settings)
{
    private readonly ISettingsService _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public Settings Current => _settings.Settings;

    /// <summary>Why the last change was not saved; empty if it was.</summary>
    public string Error { get; private set; } = "";

    /// <summary>
    /// Change a setting; <see cref="SettingsBinding"/> applies it to the running services. The menu only offers
    /// valid combinations, so validation failing here is a bug.
    /// </summary>
    public void Change(Action<Settings> change) => Try(() => _settings.Change(change));

    /// <summary>Make a change that is kept somewhere else, such as starting with Windows.</summary>
    public void Try(Action change)
    {
        ArgumentNullException.ThrowIfNull(change);
        try
        {
            change();
            Error = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Error = ex.Message;
        }
    }

    /// <summary>Report the result of a change made elsewhere: why it failed, or empty.</summary>
    public void Report(string error) => Error = error;
}
