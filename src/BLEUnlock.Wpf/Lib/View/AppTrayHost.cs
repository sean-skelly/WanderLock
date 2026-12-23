using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Windows;

namespace BLEUnlock.Wpf.View;

/// <summary>
/// The app-shell actions behind the tray menu: Lock Screen Now, the About and Set Password… windows, the update
/// alerts, installing the sign-in plug-in, Quit. What the update dialog offers is <see cref="UpdatePrompt"/>, and
/// the elevated copy's command line is <see cref="UnlockSupportCommand.ElevatedArguments"/>.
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
    [ExcludeFromCodeCoverage(Justification = "Opens a WPF window")]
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

    [ExcludeFromCodeCoverage(Justification = "Starts the elevated installer, with a UAC prompt")]
    public void InstallUnlockSupport() => RunElevated(UnlockSupportCommand.InstallSwitch);

    [ExcludeFromCodeCoverage(Justification = "Starts the elevated uninstaller, with a UAC prompt")]
    public void RemoveUnlockSupport() => RunElevated(UnlockSupportCommand.UninstallSwitch);

    /// <summary>
    /// Start this app again as administrator (one UAC prompt) with an install switch; that copy does the work,
    /// reports it and exits.
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Starts a process as administrator; its command line, ElevatedArguments, is tested")]
    private static void RunElevated(string command)
    {
        var processPath = Environment.ProcessPath ?? "";
        var start = new ProcessStartInfo(processPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = UnlockSupportCommand.ElevatedArguments(processPath, AppContext.BaseDirectory, command),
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
    [ExcludeFromCodeCoverage(Justification = "Opens a modal WPF window")]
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
    [ExcludeFromCodeCoverage(Justification = "Shows message boxes")]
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

    [ExcludeFromCodeCoverage(Justification = "Shows a task dialog; what it offers and opens, UpdatePrompt, is tested")]
    private void ShowUpdateAvailable(UpdateCheckResult result)
    {
        var buttons = new Dictionary<UpdateChoice, System.Windows.Forms.TaskDialogButton>
        {
            [UpdateChoice.Download] = new(_strings[Text.DownloadUpdate]),
            [UpdateChoice.OpenReleases] = new(_strings[Text.OpenReleases]),
            [UpdateChoice.Cancel] = System.Windows.Forms.TaskDialogButton.Cancel,
        };
        var page = new System.Windows.Forms.TaskDialogPage
        {
            Caption = "BLE Unlock Win",
            Heading = _strings[Text.UpdateAvailableTitle],
            Text = _strings.Format(Text.UpdateAvailableMessage, result.Version),
            Icon = System.Windows.Forms.TaskDialogIcon.Information,
        };
        foreach (var choice in UpdatePrompt.Choices(result))
            page.Buttons.Add(buttons[choice]);

        var chosen = UpdateChoice.Cancel;
        try
        {
            var button = System.Windows.Forms.TaskDialog.ShowDialog(page, System.Windows.Forms.TaskDialogStartupLocation.CenterScreen);
            foreach (var (choice, shown) in buttons)
            {
                if (shown == button)
                    chosen = choice;
            }
        }
        catch (InvalidOperationException)
        {
            // Without visual styles there is no task dialog: ask with a plain message box instead.
            var answer = MessageBox.Show($"{_strings.Format(Text.UpdateAvailableMessage, result.Version)}\n\n{_strings[Text.OpenReleasePage]}",
                _strings[Text.UpdateAvailableTitle], MessageBoxButton.OKCancel, MessageBoxImage.Information);
            chosen = answer == MessageBoxResult.OK ? UpdateChoice.OpenReleases : UpdateChoice.Cancel;
        }

        var url = UpdatePrompt.UrlFor(result, chosen);
        if (url.Length > 0)
            _urls.Open(url);
    }

    [ExcludeFromCodeCoverage(Justification = "Shuts the WPF app down")]
    public void Quit()
    {
        if (Application.Current is App app)
            app.Quit();
    }
}
