namespace BLEUnlock.Windows;

/// <summary>Where the app keeps its files on Windows.</summary>
/// <param name="Settings">The settings.</param>
/// <param name="Password">The unlock password, encrypted.</param>
/// <param name="EventScript">The user's event script, if there is one.</param>
/// <param name="Logs">The folder for the logs.</param>
public sealed record WindowsAppFiles(string Settings, string Password, string EventScript, string Logs)
{
    /// <summary><c>%APPDATA%\BLEUnlockWin</c>, and the logs in <see cref="WindowsLogFolder"/>.</summary>
    public static WindowsAppFiles Default { get; } = Beside(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "settings.json"))
        with { Logs = WindowsLogFolder.DefaultPath };

    /// <summary>Everything in the folder of this settings file, so that a test never touches the user's own files.</summary>
    public static WindowsAppFiles Beside(string settingsFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(settingsFile))!;
        return new WindowsAppFiles(settingsFile, Path.Combine(folder, "password.bin"), Path.Combine(folder, "event.ps1"),
            Path.Combine(folder, "logs"));
    }
}
