using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace WanderLock.Windows;

/// <summary>
/// Starts processes with no window and without waiting, for the event script.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Starts a real process; EventScript decides what to start, and is tested")]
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
