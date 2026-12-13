using System.Diagnostics;
using BLEUnlockWin.ViewModel;

namespace BLEUnlockWin.Platform;

/// <summary>Opens a URL with its default handler: the browser, or Settings for <c>ms-settings:</c>.</summary>
public sealed class ShellUrlOpener : IUrlOpener
{
    public void Open(string url)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }
}
