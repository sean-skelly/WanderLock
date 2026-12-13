using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

using BLEUnlockWin.Localization;

namespace BLEUnlockWin;

/// <summary>
/// The app-shell actions behind the tray menu. Services are resolved lazily, so the status window
/// isn't created until it is first opened.
/// </summary>
public sealed class AppTrayHost : ITrayHost
{
    private readonly IServiceProvider _services;
    private readonly IStrings _strings;
    private readonly IUrlOpener _urls;
    private AboutWindow? _about;
    private bool _settingPassword;

    public AppTrayHost(IServiceProvider services, IStrings strings, IUrlOpener urls)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        _urls = urls ?? throw new ArgumentNullException(nameof(urls));
    }

    public void ShowStatusWindow()
    {
        var window = _services.GetRequiredService<MainWindow>();
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>
    /// An explicit request, so it always really locks, even while automation is a dry run. Uses the same
    /// options as automatic locks (screensaver, screen off), as macOS does.
    /// </summary>
    public void LockScreenNow()
    {
        _services.GetRequiredService<ManualLock>().LockNow();
    }

    /// <summary>The About window; one at a time, brought to the front if already open (as the macOS AboutBox).</summary>
    public void ShowAbout()
    {
        if (_about is null)
        {
            _about = new AboutWindow(new AboutViewModel(_strings, _urls, AppInfo.Version));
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
            var dialog = new SetPasswordWindow(new SetPasswordViewModel(
                _services.GetRequiredService<IPasswordStore>(), _strings));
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
                MessageBox.Show(_strings.T("update_up_to_date"), caption, MessageBoxButton.OK, MessageBoxImage.Information);
                break;
            default:
                MessageBox.Show($"{_strings.T("update_check_failed")}\n\n{result.Error}", caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
        }
    }

    private void ShowUpdateAvailable(UpdateCheckResult result)
    {
        var download = new System.Windows.Forms.TaskDialogButton(_strings.T("download_update"));
        var releases = new System.Windows.Forms.TaskDialogButton(_strings.T("open_releases"));
        var page = new System.Windows.Forms.TaskDialogPage
        {
            Caption = "BLE Unlock Win",
            Heading = _strings.T("update_available_title"),
            Text = _strings.T("update_available_message", result.Version),
            Icon = System.Windows.Forms.TaskDialogIcon.Information,
        };
        if (result.DownloadUrl != null)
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
            var answer = MessageBox.Show($"{_strings.T("update_available_message", result.Version)}\n\n{_strings.T("open_release_page")}",
                _strings.T("update_available_title"), MessageBoxButton.OKCancel, MessageBoxImage.Information);
            chosen = answer == MessageBoxResult.OK ? releases : System.Windows.Forms.TaskDialogButton.Cancel;
        }

        if (chosen == download && result.DownloadUrl != null)
            _urls.Open(result.DownloadUrl.OriginalString);
        else if (chosen == releases && result.ReleaseUrl != null)
            _urls.Open(result.ReleaseUrl.OriginalString);
    }

    public void Quit()
    {
        if (Application.Current is App app)
            app.Quit();
    }
}
