namespace BLEUnlock.Windows;

/// <summary>How the event script runs on Windows: with Windows PowerShell, without a window (PLAN §6 decision 2).</summary>
public static class WindowsEventScript
{
    /// <summary>Windows PowerShell by full path: a powershell.exe next to the app or in the current folder must never run instead.</summary>
    public static readonly string PowerShellPath =
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    public static EventScriptCommand CommandFor(string scriptPath) => new(scriptPath, PowerShellPath,
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", scriptPath]);
}
