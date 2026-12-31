using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace WanderLock.Windows;

/// <summary>
/// Starts processes without a console window and without waiting: the event script, and Notepad to edit it.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Starts a real process; EventScript and EventScriptEditor decide what to start, and are tested")]
public sealed class ProcessLauncher : IProcessLauncher
{
    public void Start(string fileName, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info);
    }
}
