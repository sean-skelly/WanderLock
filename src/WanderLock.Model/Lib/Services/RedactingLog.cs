using System.Text.RegularExpressions;

namespace WanderLock.Services;

/// <summary>
/// Passes lines on to another log without what error messages may bring in: the user's folder becomes "~", other paths
/// keep only the file name, and Bluetooth addresses are left out. A safety net; no line should hold them to begin with.
/// </summary>
/// <param name="userFolder">The user's own folder, which usually holds their name; empty if there is none.</param>
public sealed partial class RedactingLog(ILog inner, string userFolder) : ILog
{
    private readonly ILog _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly Regex? _userFolder = (userFolder ?? throw new ArgumentNullException(nameof(userFolder))).Length == 0 ? null
        : new Regex(string.Join(@"[\\/]", userFolder.Split('\\', '/').Select(Regex.Escape)) + @"(?!\w)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public void Write(LogDetail detail, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = _userFolder?.Replace(message, "~") ?? message;
        text = WindowsFolders().Replace(text, "…${last}");
        text = UnixFolders().Replace(text, "…/");
        _inner.Write(detail, BluetoothAddress().Replace(text, "<address>"));
    }

    /// <summary>The folders of <c>C:\Some Folder\file.txt</c>, written with either slash, up to the last one.</summary>
    [GeneratedRegex("""\b[A-Za-z]:(?<last>[\\/])(?:[^\\/:*?"<>|\r\n]+(?<last>[\\/]))*""", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsFolders();

    /// <summary>The folders of <c>/home/someone/file.txt</c>, but not a web address or "and/or".</summary>
    [GeneratedRegex(@"(?<![\w:/~…])/(?:[^/\s:]+/)+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixFolders();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{2}(?:[:-][0-9A-Fa-f]{2}){5}\b", RegexOptions.CultureInvariant)]
    private static partial Regex BluetoothAddress();
}
