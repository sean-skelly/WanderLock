namespace BLEUnlock.Windows;

/// <summary>
/// Where the logs go on Windows: <c>%LOCALAPPDATA%\BLEUnlockWin\logs</c>. The local folder, because they belong to this
/// PC; the settings' <c>%APPDATA%</c> can follow the user to others. (On macOS the place would be <c>~/Library/Logs</c>,
/// on Linux <c>~/.local/state</c>.)
/// </summary>
public static class WindowsLogFolder
{
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BLEUnlockWin", "logs");
}
