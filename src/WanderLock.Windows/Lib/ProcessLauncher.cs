using System.Diagnostics;

namespace WanderLock.Windows;

/// <summary>
/// Starts processes without a console window and without waiting: the event script, and Notepad to edit it.
/// </summary>
public sealed class ProcessLauncher : IProcessLauncher
{
    public void Start(string fileName, IReadOnlyList<string> arguments, Action<int>? ended = null)
    {
        var info = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        var process = Process.Start(info);
        if (process is null)
            return;
        if (ended is null)
        {
            process.Dispose();
            return;
        }
        process.Exited += (_, _) =>
        {
            var exitCode = process.ExitCode;
            process.Dispose();
            ended(exitCode);
        };
        process.EnableRaisingEvents = true; // last: it also tells of a process that has ended already
    }
}
