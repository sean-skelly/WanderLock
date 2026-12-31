namespace WanderLock.ViewModel;

/// <summary>
/// Actions only the app shell can perform for the tray menu.
/// </summary>
public interface ITrayHost
{
    void ShowAbout();
    void Quit();

    /// <summary>Open Windows' Bluetooth settings, where the phone is paired.</summary>
    void OpenBluetoothSettings();

    /// <summary>Edit Event Actions…: open the user's event script in an editor, and create it first if there is none.</summary>
    void EditEventActions();

    /// <summary>
    /// Set Password…: ask for the user's password and store it (macOS <c>askPassword</c>), or remove the stored one. On
    /// Windows an elevated copy of the app does (one UAC prompt).
    /// </summary>
    void ShowSetPassword();

    /// <summary>
    /// Install the sign-in plug-in, from an elevated copy of the app (one UAC prompt), which also asks for the password if
    /// none is stored.
    /// </summary>
    void InstallUnlockSupport();

    /// <summary>Remove the sign-in plug-in and the stored passwords, from an elevated copy of the app.</summary>
    void RemoveUnlockSupport();

    /// <summary>Show the result of Check for Updates… (macOS: an alert with Download / Open Releases).</summary>
    void ShowUpdateResult(UpdateCheckResult result);
}
