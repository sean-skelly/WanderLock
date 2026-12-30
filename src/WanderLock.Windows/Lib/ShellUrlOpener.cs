using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace WanderLock.Windows;

/// <summary>Opens a URL with its default handler: the browser, or Settings for <c>ms-settings:</c>.</summary>
[ExcludeFromCodeCoverage(Justification = "Opens the browser or Settings")]
public sealed class ShellUrlOpener : IUrlOpener
{
    public void Open(string url)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }
}
