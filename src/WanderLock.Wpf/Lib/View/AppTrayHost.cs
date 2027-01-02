using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Windows;

namespace WanderLock.Wpf.View;

/// <summary>
/// The app-shell actions behind the tray menu: the About window, the update alerts, starting the elevated copy that sets up
/// unlocking, Quit. What the update dialog offers is <see cref="UpdatePrompt"/>, and
/// the elevated copy's command line is <see cref="UnlockSupportCommand.ElevatedArguments"/>.
/// </summary>
/// <param name="log">Told how each run of the elevated copy went.</param>
public sealed class AppTrayHost(IPasswordStore passwords, IStrings strings, IUrlOpener urls, ILogFolder logs,
    IUnlockSupport unlockSupport, EventScriptEditor eventScript, ILog log) : ITrayHost
{
    private readonly IPasswordStore _passwords = passwords ?? throw new ArgumentNullException(nameof(passwords));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private readonly IUrlOpener _urls = urls ?? throw new ArgumentNullException(nameof(urls));
    private readonly ILogFolder _logs = logs ?? throw new ArgumentNullException(nameof(logs));
    private readonly IUnlockSupport _unlockSupport = unlockSupport ?? throw new ArgumentNullException(nameof(unlockSupport));
    private readonly EventScriptEditor _eventScript = eventScript ?? throw new ArgumentNullException(nameof(eventScript));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private AboutWindow? _about;
    private bool _elevatedCopyRuns;
    private const int ERROR_CANCELLED = 1223; // the UAC prompt was declined

    /// <summary>The About window; one at a time, brought to the front if already open (as the macOS AboutBox).</summary>
    [ExcludeFromCodeCoverage(Justification = "Opens a WPF window")]
    public void ShowAbout()
    {
        if (_about is null)
        {
            _about = new AboutWindow(new AboutViewModel(_strings, _urls, _logs, BuildInfo.Version, ThirdPartyNotices.Read()));
            _about.Closed += (_, _) => _about = null;
        }
        _about.Show();
        _about.Activate();
    }

    public void OpenBluetoothSettings() => _urls.Open("ms-settings:bluetooth");

    [ExcludeFromCodeCoverage(Justification = "Opens Notepad or a message box; EventScriptEditor does the work, and is tested")]
    public void EditEventActions()
    {
        var error = _eventScript.Open();
        if (error.Length > 0)
            MessageBox.Show(_strings.Format(Text.EventActionsFailed, error), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    [ExcludeFromCodeCoverage(Justification = "Starts the elevated installer, with a UAC prompt")]
    public void InstallUnlockSupport() => _ = RunElevatedAsync(UnlockSupportCommand.InstallSwitch, "Installing unlock support", InstalledNow);

    [ExcludeFromCodeCoverage(Justification = "Starts the elevated uninstaller, with a UAC prompt")]
    public void RemoveUnlockSupport() => _ = RunElevatedAsync(UnlockSupportCommand.UninstallSwitch, "Removing unlock support", InstalledNow);

    [ExcludeFromCodeCoverage(Justification = "Starts the elevated copy that shows the password dialog, with a UAC prompt")]
    public void ShowSetPassword() => _ = RunElevatedAsync(UnlockSupportCommand.SetPasswordSwitch, "Setting or removing the password", StoredNow);

    [ExcludeFromCodeCoverage(Justification = "A log text, used only with the elevated copy")]
    private string InstalledNow() => $"it is {(_unlockSupport.IsInstalled ? "installed" : "not installed")} now, and {StoredNow()}";

    [ExcludeFromCodeCoverage(Justification = "A log text, used only with the elevated copy")]
    private string StoredNow() => _passwords.HasPassword ? "a password is stored" : "no password is stored";

    /// <summary>
    /// Start this app again as administrator (one UAC prompt) with one of the switches of
    /// <see cref="UnlockSupportCommand"/>; that copy does the work, reports it and exits. Its exit code goes to the log
    /// (<see cref="UnlockSupportResult"/>). One at a time: another waits for the user already.
    /// </summary>
    /// <param name="stateNow">What the log says about the result.</param>
    [ExcludeFromCodeCoverage(Justification = "Starts a process as administrator; its command line, ElevatedArguments, is tested")]
    private async Task RunElevatedAsync(string command, string what, Func<string> stateNow)
    {
        if (_elevatedCopyRuns)
            return;
        _elevatedCopyRuns = true;
        _log.Info($"{what}: started");
        var processPath = Environment.ProcessPath ?? "";
        var start = new ProcessStartInfo(processPath)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = UnlockSupportCommand.ElevatedArguments(processPath, AppContext.BaseDirectory, command),
        };
        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                _log.Info($"{what}: Windows gave no process to wait for, so the result is unknown");
                return;
            }
            await process.WaitForExitAsync();
            _log.Info($"{what}: {UnlockSupportResult.Describe(process.ExitCode)}; {stateNow()}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            _log.Info($"{what}: canceled at Windows' administrator prompt, so nothing changed");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _log.Problem($"{what} failed", ex);
        }
        finally
        {
            _elevatedCopyRuns = false;
        }
    }

    /// <summary>
    /// The macOS alerts after Check for Updates…: Download / Open Releases / Cancel when a newer release exists.
    /// </summary>
    [ExcludeFromCodeCoverage(Justification = "Shows message boxes")]
    public void ShowUpdateResult(UpdateCheckResult result)
    {
        const string caption = AppInfo.Name;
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
            Caption = AppInfo.Name,
            Heading = _strings[UpdatePrompt.Heading(result)],
            Text = _strings.Format(Text.UpdateAvailableMessage, result.Version),
            Icon = result.IsImportant ? System.Windows.Forms.TaskDialogIcon.Warning : System.Windows.Forms.TaskDialogIcon.Information,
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
                _strings[UpdatePrompt.Heading(result)], MessageBoxButton.OKCancel, result.IsImportant ? MessageBoxImage.Warning : MessageBoxImage.Information);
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
