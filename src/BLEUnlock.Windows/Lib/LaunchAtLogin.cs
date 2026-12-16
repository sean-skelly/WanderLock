using Microsoft.Win32;

namespace BLEUnlock.Windows;

/// <summary>
/// Launch at Login through the per-user <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> key
/// (PLAN §6 decision 3).
/// </summary>
/// <param name="command">The command line to run at sign-in.</param>
/// <param name="keyPath">The Run key under HKCU (tests use their own key).</param>
/// <param name="valueName">The value name in the Run key.</param>
public sealed class RegistryLaunchAtLogin(string command, string keyPath = RegistryLaunchAtLogin.RunKeyPath, string valueName = RegistryLaunchAtLogin.DefaultValueName) : ILaunchAtLogin
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "BLEUnlockWin";

    private readonly string _command = command;
    private readonly string _keyPath = keyPath;
    private readonly string _valueName = valueName;

    /// <summary>The quoted path of the running executable.</summary>
    public static string CurrentExecutableCommand() => $"\"{Environment.ProcessPath}\"";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_keyPath);
            return key?.GetValue(_valueName) is string;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(_keyPath);
            key.SetValue(_valueName, _command);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: true);
            key?.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }
}
