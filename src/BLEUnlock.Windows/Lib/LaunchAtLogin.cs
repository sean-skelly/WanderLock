using Microsoft.Win32;

namespace BLEUnlock.Windows;

/// <summary>
/// Start with Windows (macOS "Launch at Login") through the per-user <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> key
/// (PLAN §6 decision 3). The user can also turn it off in Windows (Settings › Apps › Startup, or Task Manager), which
/// leaves the Run value and notes the choice under <c>Explorer\StartupApproved\Run</c>.
/// </summary>
/// <param name="command">The command line to run at sign-in.</param>
/// <param name="log">Told about each change, and one that fails.</param>
/// <param name="keyPath">The key under HKCU that holds both keys (tests use their own).</param>
/// <param name="valueName">The value name in both keys.</param>
public sealed class RegistryLaunchAtLogin(string command, ILog log, string keyPath = RegistryLaunchAtLogin.CurrentVersionPath, string valueName = RegistryLaunchAtLogin.DefaultValueName) : ILaunchAtLogin
{
    public const string CurrentVersionPath = @"Software\Microsoft\Windows\CurrentVersion";
    public const string DefaultValueName = "BLEUnlockWin";

    private readonly string _command = command;
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly string _runKeyPath = $@"{keyPath}\Run";
    private readonly string _approvedKeyPath = $@"{keyPath}\Explorer\StartupApproved\Run";
    private readonly string _valueName = valueName;

    /// <summary>The quoted path of the running executable.</summary>
    public static string CurrentExecutableCommand() => $"\"{Environment.ProcessPath}\"";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath);
            return key?.GetValue(_valueName) is string && !IsTurnedOffInWindows();
        }
    }

    /// <summary>
    /// Windows' format isn't documented: twelve bytes, of which the first is even while the app may start and odd once the
    /// user has turned it off. Without a value it may start.
    /// </summary>
    private bool IsTurnedOffInWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_approvedKeyPath);
        return key?.GetValue(_valueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    public void SetEnabled(bool enabled)
    {
        try
        {
            Write(enabled);
        }
        catch (Exception ex)
        {
            _log.Problem("Start with Windows can't be changed", ex);
            throw;
        }
        _log.Info($"Start with Windows: turned {(enabled ? "on" : "off")}");
    }

    private void Write(bool enabled)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(_runKeyPath);
            key.SetValue(_valueName, _command);
            // The user's newer choice, made in our menu, replaces the one made in Windows.
            using var approved = Registry.CurrentUser.OpenSubKey(_approvedKeyPath, writable: true);
            approved?.DeleteValue(_valueName, throwOnMissingValue: false);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: true);
            key?.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }
}
