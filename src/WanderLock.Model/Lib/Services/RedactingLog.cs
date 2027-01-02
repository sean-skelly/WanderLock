using System.Text.RegularExpressions;

namespace WanderLock.Services;

/// <summary>
/// Passes lines on to another log without what error messages may bring in: the user's folder becomes "~", other paths
/// keep only the file name, and Bluetooth addresses and the names and IDs of the account and the computer are left out.
/// A safety net; no line should hold them to begin with.
/// </summary>
/// <param name="userFolder">The user's own folder, which usually holds their name; empty if there is none.</param>
/// <param name="accountName">The name the user signs in with; empty if unknown.</param>
/// <param name="computerName">The computer's name; empty if unknown.</param>
public sealed partial class RedactingLog(ILog inner, string userFolder, string accountName, string computerName) : ILog
{
    /// <summary>A shorter name is only left out of "computer\account", because it could be part of any sentence.</summary>
    private const int ShortestNameAlone = 3;

    private readonly ILog _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly Regex? _userFolder = (userFolder ?? throw new ArgumentNullException(nameof(userFolder))).Length == 0 ? null
        : new Regex(string.Join(@"[\\/]", userFolder.Split('\\', '/').Select(Regex.Escape)) + @"(?!\w)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly Regex? _computerAndAccount = Word($@"{Regex.Escape(computerName)}\\{Regex.Escape(accountName)}",
        Math.Min(computerName.Length, accountName.Length) > 0, RegexOptions.IgnoreCase);
    private readonly Regex? _computer = Word(Regex.Escape(computerName), computerName.Length >= ShortestNameAlone,
        RegexOptions.IgnoreCase);

    /// <summary>Only as it is written: an account can be called Will or Mark.</summary>
    private readonly Regex? _account = Word(Regex.Escape(accountName), accountName.Length >= ShortestNameAlone,
        RegexOptions.None);

    public void Write(LogDetail detail, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = _userFolder?.Replace(message, "~") ?? message;
        text = NetworkFolders().Replace(text, "…${last}");
        text = WindowsFolders().Replace(text, "…${last}");
        text = UnixFolders().Replace(text, "…/");
        text = AccountId().Replace(text, "<account ID>");
        text = BluetoothAddress().Replace(text, "<address>");
        text = _computerAndAccount?.Replace(text, @"<computer>\<account>") ?? text;
        text = _computer?.Replace(text, "<computer>") ?? text;
        _inner.Write(detail, _account?.Replace(text, "<account>") ?? text);
    }

    private static Regex? Word(string pattern, bool isUsed, RegexOptions options) =>
        isUsed ? new Regex($@"(?<!\w){pattern}(?!\w)", options | RegexOptions.CultureInvariant) : null;

    /// <summary>The server and folders of <c>\\server\share\file.txt</c> or <c>file://server/share/file.txt</c>, up to the
    /// last one.</summary>
    [GeneratedRegex("""(?:(?<![\\/])\\\\(?:\?\\)?|(?<=\bfile:)//)(?:[^\\/:*?"<>|\r\n]+(?<last>[\\/]))+""", RegexOptions.CultureInvariant)]
    private static partial Regex NetworkFolders();

    /// <summary>The folders of <c>C:\Some Folder\file.txt</c>, written with either slash, up to the last one.</summary>
    [GeneratedRegex("""\b[A-Za-z]:(?<last>[\\/])(?:[^\\/:*?"<>|\r\n]+(?<last>[\\/]))*""", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsFolders();

    /// <summary>The folders of <c>/home/someone/file.txt</c>, but not a web address or "and/or".</summary>
    [GeneratedRegex(@"(?<![\w:/~…])/(?:[^/\s:]+/)+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixFolders();

    /// <summary>The ID of one account (a SID), but not those that are the same on every computer.</summary>
    [GeneratedRegex(@"\bS-1-(?:5-21|12-1)(?:-\d+)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccountId();

    /// <summary>An address, or several joined as in Windows' device IDs, such as
    /// <c>Bluetooth#Bluetooth00:11:22:33:44:55-00:11:22:33:44:66</c> or <c>DEV_001122334455</c>.</summary>
    [GeneratedRegex(@"(?:(?<![0-9A-Za-z])|(?<=Bluetooth(?:LE)?))[0-9A-Fa-f]{2}(?:[:-][0-9A-Fa-f]{2}){5,}(?![0-9A-Za-z])|(?<=DEV_)[0-9A-Fa-f]{12}(?![0-9A-Za-z])",
        RegexOptions.CultureInvariant)]
    private static partial Regex BluetoothAddress();
}
