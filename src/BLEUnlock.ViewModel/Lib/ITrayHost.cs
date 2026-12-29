namespace BLEUnlock.ViewModel;

/// <summary>
/// Actions only the app shell can perform for the tray menu.
/// </summary>
public interface ITrayHost
{
    void ShowAbout();
    void Quit();

    /// <summary>Open Windows' Bluetooth settings, where the phone is paired.</summary>
    void OpenBluetoothSettings();

    /// <summary>Set Password…: ask for the Windows password and store it (macOS <c>askPassword</c>).</summary>
    void ShowSetPassword();

    /// <summary>Install the sign-in plug-in, from an elevated copy of the app (one UAC prompt).</summary>
    void InstallUnlockSupport();

    /// <summary>Remove the sign-in plug-in, from an elevated copy of the app.</summary>
    void RemoveUnlockSupport();

    /// <summary>Show the result of Check for Updates… (macOS: an alert with Download / Open Releases).</summary>
    void ShowUpdateResult(UpdateCheckResult result);
}
