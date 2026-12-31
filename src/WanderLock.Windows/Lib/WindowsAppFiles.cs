using WanderLock.Windows.CredentialProvider;

namespace WanderLock.Windows;

/// <summary>Where the app keeps its files on Windows.</summary>
/// <param name="Settings">The settings.</param>
/// <param name="Passwords">The folder with the unlock passwords, which only the sign-in plug-in can read.</param>
/// <param name="EventScript">The user's event script, if there is one.</param>
/// <param name="Logs">The folder for the logs.</param>
public sealed record WindowsAppFiles(string Settings, string Passwords, string EventScript, string Logs)
{
    /// <summary>
    /// <c>%APPDATA%\WanderLock</c>, but the logs in <see cref="WindowsLogFolder"/> and the passwords with the plug-in.
    /// </summary>
    public static WindowsAppFiles Default { get; } = Beside(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WanderLock", "settings.json")) with
    {
        Logs = WindowsLogFolder.DefaultPath,
        Passwords = PasswordVault.DefaultFolder,
    };

    /// <summary>Everything in the folder of this settings file, so that a test never touches the user's own files.</summary>
    public static WindowsAppFiles Beside(string settingsFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(settingsFile))!;
        return new WindowsAppFiles(settingsFile, Path.Combine(folder, "data"), Path.Combine(folder, "event-actions.ps1"),
            Path.Combine(folder, "logs"));
    }
}
