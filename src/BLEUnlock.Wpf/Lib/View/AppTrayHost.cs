using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace BLEUnlock.Wpf.View;

/// <summary>
/// The app-shell actions behind the tray menu: Lock Screen Now, the About and Set Password… windows, the update
/// alerts, installing the sign-in plug-in, Quit.
/// </summary>
public sealed class AppTrayHost(ManualLock manualLock, IPasswordStore passwords, IStrings strings, IUrlOpener urls) : ITrayHost
{
    private readonly ManualLock _manualLock = manualLock ?? throw new ArgumentNullException(nameof(manualLock));
    private readonly IPasswordStore _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly IUrlOpener _urls = urls ?? throw new ArgumentNullException(nameof(urls));
    private AboutWindow? _about;
    private bool _settingPassword;

    /// <summary>
    /// An explicit request, so it always really locks, even while automation is a dry run. Uses the same
    /// options as automatic locks (screensaver, screen off), as macOS does.
    /// </summary>
    public void LockScreenNow()
    {
        _manualLock.LockNow();
    }

    /// <summary>The About window; one at a time, brought to the front if already open (as the macOS AboutBox).</summary>
    public void ShowAbout()
    {
        if (_about is null)
        {
            _about = new AboutWindow(new AboutViewModel(_strings, _urls, BuildInfo.Version));
            _about.Closed += (_, _) => _about = null;
        }
        _about.Show();
        _about.Activate();
    }

    public void OpenBluetoothSettings() => _urls.Open("ms-settings:bluetooth");

    public void InstallUnlockSupport() => RunElevated(UnlockSupportCommand.InstallSwitch);

    public void RemoveUnlockSupport() => RunElevated(UnlockSupportCommand.UninstallSwitch);

    /// <summary>
    /// Start this app again as administrator (one UAC prompt) with an install switch; that copy does the work,
    /// reports it and exits. Run as <c>dotnet BLEUnlockWin.dll</c>, the same command is used.
    /// </summary>
    private static void RunElevated(string command)
    {
        var processPath = Environment.ProcessPath ?? "";
        var viaDotnet = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(processPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = viaDotnet
                ? $"exec \"{Path.Combine(AppContext.BaseDirectory, "BLEUnlockWin.dll")}\" {command}"
                : command,
        };
        try
        {
            Process.Start(start);
        }
        catch (Win32Exception)
        {
            // The UAC prompt was declined: nothing changes.
        }
    }

    /// <summary>Set Password…: a modal dialog, as the macOS alert; one at a time.</summary>
    public void ShowSetPassword()
    {
        if (_settingPassword)
            return;
        _settingPassword = true;
        try
        {
            var dialog = new SetPasswordWindow(new SetPasswordViewModel(_passwords, _strings));
            dialog.ShowDialog();
        }
        finally
        {
            _settingPassword = false;
        }
    }

    /// <summary>
    /// The macOS alerts after Check for Updates…: Download / Open Releases / Cancel when a newer release exists.
    /// </summary>
    public void ShowUpdateResult(UpdateCheckResult result)
    {
        const string caption = "BLE Unlock Win";
        switch (result.Status)
        {
            case UpdateCheckStatus.Available:
                ShowUpdateAvailable(result);
                break;
            case UpdateCheckStatus.UpToDate:
                MessageBox.Show(_strings[Text.UpdateUpToDate], caption, MessageBoxButton.OK, MessageBoxImage.Information);
                break;
            default:
                MessageBox.Show($"{_strings[Text.UpdateCheckFailed]}\n\n{result.Error}", caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
        }
    }

    private void ShowUpdateAvailable(UpdateCheckResult result)
    {
        var download = new System.Windows.Forms.TaskDialogButton(_strings[Text.DownloadUpdate]);
        var releases = new System.Windows.Forms.TaskDialogButton(_strings[Text.OpenReleases]);
        var page = new System.Windows.Forms.TaskDialogPage
        {
            Caption = "BLE Unlock Win",
            Heading = _strings[Text.UpdateAvailableTitle],
            Text = _strings.Format(Text.UpdateAvailableMessage, result.Version),
            Icon = System.Windows.Forms.TaskDialogIcon.Information,
        };
        if (result.DownloadUrl is not null)
            page.Buttons.Add(download);
        page.Buttons.Add(releases);
        page.Buttons.Add(System.Windows.Forms.TaskDialogButton.Cancel);

        System.Windows.Forms.TaskDialogButton chosen;
        try
        {
            chosen = System.Windows.Forms.TaskDialog.ShowDialog(page, System.Windows.Forms.TaskDialogStartupLocation.CenterScreen);
        }
        catch (InvalidOperationException)
        {
            // Without visual styles there is no task dialog: ask with a plain message box instead.
            var answer = MessageBox.Show($"{_strings.Format(Text.UpdateAvailableMessage, result.Version)}\n\n{_strings[Text.OpenReleasePage]}",
                _strings[Text.UpdateAvailableTitle], MessageBoxButton.OKCancel, MessageBoxImage.Information);
            chosen = answer == MessageBoxResult.OK ? releases : System.Windows.Forms.TaskDialogButton.Cancel;
        }

        if (chosen == download && result.DownloadUrl is not null)
            _urls.Open(result.DownloadUrl.OriginalString);
        else if (chosen == releases && result.ReleaseUrl is not null)
            _urls.Open(result.ReleaseUrl.OriginalString);
    }

    public void Quit()
    {
        if (Application.Current is App app)
            app.Quit();
    }
}
