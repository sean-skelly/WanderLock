using System.ComponentModel;
using System.Security;
using System.Text;

namespace WanderLock.Windows;

/// <summary>
/// Opens the user's event script in Notepad, for the menu's Edit Event Actions…. If there is none yet, it is created
/// first, with an example. The app doesn't do that when it starts: PowerShell would then run for every event, only to
/// read comments.
/// </summary>
public sealed class EventScriptEditor(string scriptPath, IProcessLauncher launcher, ILog log)
{
    /// <summary>Notepad by full path: a notepad.exe next to the app or in the current folder must never run instead.</summary>
    private static readonly string NotepadPath = Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private readonly string _scriptPath = scriptPath ?? throw new ArgumentNullException(nameof(scriptPath));
    private readonly IProcessLauncher _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary>Open the script, and create it first if it is missing. One that is there is never changed.</summary>
    /// <returns>Why it can't be opened; empty if it was.</returns>
    public string Open()
    {
        try
        {
            if (!File.Exists(_scriptPath))
                Create();
            _launcher.Start(NotepadPath, [_scriptPath]);
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
            or Win32Exception or InvalidOperationException)
        {
            _log.Problem("The event script can't be opened for editing", ex);
            return ex.Message;
        }
    }

    private void Create()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_scriptPath)!);
        // CreateNew fails if the file is there after all. Windows PowerShell needs the byte order mark to read UTF-8.
        using var file = new FileStream(_scriptPath, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(file, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        writer.Write(WindowsEventScript.NewFile);
    }
}
