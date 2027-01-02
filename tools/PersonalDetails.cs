// What FindPersonalDetails.cs looks for, and how it says where something is. Not a script of its own. Its tests are in
// src/WanderLock.Model/Test/Tools.

using System.Text.RegularExpressions;
using Match = System.Text.RegularExpressions.Match; // the tests use Moq, which has one too

namespace WanderLock.Tools;

/// <summary>Something to look at: what kind of detail, and where. Never the detail itself.</summary>
internal sealed record Finding(string What, string Where);

/// <summary>The names and Bluetooth addresses (12 digits, without separators) of the devices this PC knows.</summary>
internal sealed partial record OwnDevices(IReadOnlyList<string> Names, IReadOnlyList<string> Addresses, int SkippedNames = 0)
{
    /// <summary>Very short names, and devices that are only called what they are, would be found everywhere.</summary>
    [GeneratedRegex("^(iPhone|iPad|Apple Watch|Phone|Watch|Tag|Headphones|Headset|Keyboard|Mouse|Bluetooth.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex CommonName();

    [GeneratedRegex("DEV_([0-9A-F]{12})", RegexOptions.IgnoreCase)]
    private static partial Regex AddressInId();

    public static OwnDevices From(IEnumerable<string> names, IEnumerable<string> addresses)
    {
        var all = names.Select(name => name.Trim('\0', ' ')).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var usable = all.Where(name => name.Length >= 4 && !CommonName().IsMatch(name)).ToList();
        return new OwnDevices(usable, [.. addresses.Distinct(StringComparer.OrdinalIgnoreCase)], all.Count - usable.Count);
    }

    /// <summary>The address in the id that Windows gives a Bluetooth device; empty if there is none.</summary>
    public static string AddressIn(string deviceId) => AddressInId().Match(deviceId).Groups[1].Value;

    /// <summary>
    /// The name Windows shows for a device, from two values in the registry. Either can be a reference to a driver's
    /// text, with the text itself after the last semicolon.
    /// </summary>
    public static string DisplayName(string friendlyName, string description)
    {
        var name = friendlyName.Length > 0 ? friendlyName : description;
        return name.StartsWith('@') ? name[(name.LastIndexOf(';') + 1)..] : name;
    }
}

/// <summary>Looks for personal details in a text.</summary>
internal sealed partial class PersonalDetails
{
    [GeneratedRegex("(?<![0-9A-Fa-f:-])(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f:-])")]
    public static partial Regex Address();

    private readonly List<(string What, string Pattern)> _checks =
    [
        ("email address", @"(?i)[a-z0-9._%+-]+@(?!example\.(?:com|org|net)\b|users\.noreply\.github\.com\b)(?!github\.com\b(?<=(?:noreply|git)@github\.com))[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}\b"),
        ("path in a user profile", @"(?i)(?:\b[a-z]:[\\/]+Users|(?<![\w.])/(?:Users|home|c/Users))[\\/]+(?!Public\b)[\w.-]+"),
        ("key or token", "gh[pousr]_[A-Za-z0-9]{30,}|github_pat_\\w{20,}|AKIA[0-9A-Z]{16}|sk-[A-Za-z0-9_-]{30,}|-----BEGIN [A-Z ]*PRIVATE KEY"),
        ("AI session line", @"(?i)co-authored-by[:].*(?:claude|anthropic|copilot|openai|codex|cursor)|generated with \[|claude\.ai/(?:code|chat|share)"),
    ];

    private readonly HashSet<string> _ownAddresses;
    private readonly HashSet<string> _committedAddresses;

    /// <param name="root">This repository's folder.</param>
    /// <param name="committedAddresses">The Bluetooth addresses in the last commit: made up, or reported before.</param>
    public PersonalDetails(string root, string userName, string computerName, OwnDevices own, IEnumerable<string> committedAddresses)
    {
        // With either kind of slash, and doubled ones, as in JSON.
        _checks.Add(("this repository's folder", "(?i)" + string.Join(@"[\\/]+", root.Split('\\', '/').Select(Regex.Escape))));
        if (userName.Length > 0) _checks.Add(("user name", AnyOf([userName])));
        if (computerName.Length > 0) _checks.Add(("computer name", AnyOf([computerName])));
        if (own.Names.Count > 0) _checks.Add(("name of one of your devices", AnyOf(own.Names)));
        if (own.Addresses.Count > 0)
        {
            var addresses = own.Addresses.Select(address => string.Join("[:-]?", address.Chunk(2).Select(pair => new string(pair))));
            _checks.Add(("address of one of your devices", $"(?i)(?<![0-9a-f])(?:{string.Join('|', addresses)})(?![0-9a-f])"));
        }
        _ownAddresses = own.Addresses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _committedAddresses = committedAddresses.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string AnyOf(IEnumerable<string> texts) =>
        $"(?i)(?<![A-Za-z0-9])(?:{string.Join('|', texts.Select(Regex.Escape))})(?![A-Za-z0-9])";

    /// <summary>Every detail in a text.</summary>
    /// <param name="locate">Turns the text before a detail into the place to report.</param>
    /// <param name="isDiff">Leave out removed lines: they were reported where they were added.</param>
    public List<Finding> Find(string text, Func<string, string> locate, bool isDiff = false)
    {
        var found = new List<Finding>();
        foreach (var (what, pattern) in _checks)
        {
            foreach (Match match in Regex.Matches(text, pattern)) Add(what, match);
        }
        foreach (Match match in Address().Matches(text))
        {
            if (!_committedAddresses.Contains(match.Value) && !_ownAddresses.Contains(match.Value.Replace(":", "").Replace("-", "")))
                Add("unknown address: made up?", match);
        }
        return found;

        void Add(string what, Match match)
        {
            var line = text.LastIndexOf('\n', Math.Max(match.Index - 1, 0)) + 1;
            if (isDiff && text[line] == '-') return;
            // An email address can take in the plus sign that marks an added line. That sign still says which line it is.
            var before = isDiff ? Math.Max(match.Index, line + 1) : match.Index;
            found.Add(new Finding(what, Mask(locate(text[..before]))));
        }
    }

    /// <summary>The place can hold a detail too, such as a file's name.</summary>
    private string Mask(string where) => Address().Replace(
        _checks.Aggregate(where, (text, check) => Regex.Replace(text, check.Pattern, "***", RegexOptions.IgnoreCase)), "***");
}

/// <summary>Turns the text before a detail into the place to report.</summary>
internal static partial class Places
{
    private const RegexOptions LastLine = RegexOptions.RightToLeft | RegexOptions.Multiline;

    [GeneratedRegex(@"^\+\+\+ b/(.*?)\t?$", LastLine)]
    private static partial Regex DiffFile();

    [GeneratedRegex(@"^@@ \S+ \+(\d+)(?:,\d+)? @@.*$", LastLine)]
    private static partial Regex Hunk();

    [GeneratedRegex(@"\n\+")]
    private static partial Regex AddedLine();

    [GeneratedRegex("^COMMIT ([0-9a-f]+)$", LastLine)]
    private static partial Regex Commit();

    [GeneratedRegex("^diff --git a/.* b/(.*)$", LastLine)]
    private static partial Regex HistoryFile();

    [GeneratedRegex("^\u0001(.*)$", LastLine)]
    private static partial Regex Heading();

    /// <summary>In the output of <c>git diff -U0</c>: the file and the line.</summary>
    public static string InDiff(string before)
    {
        var hunk = Hunk().Match(before);
        if (!hunk.Success || hunk.Index < before.LastIndexOf("\ndiff --git ", StringComparison.Ordinal)) return "a file's name";
        var line = int.Parse(hunk.Groups[1].Value) + AddedLine().Count(before[hunk.Index..]) - 1;
        return $"{DiffFile().Match(before).Groups[1].Value}:{line}";
    }

    /// <summary>In the output of <c>git log -p</c>, where each commit starts with COMMIT and its hash.</summary>
    public static string InHistory(string before)
    {
        var inFile = before.LastIndexOf("\ndiff --git ", StringComparison.Ordinal) > before.LastIndexOf("\nCOMMIT ", StringComparison.Ordinal);
        return $"commit {Commit().Match(before).Groups[1].Value}, {(inFile ? HistoryFile().Match(before).Groups[1].Value : "message or author")}";
    }

    /// <summary>In texts from GitHub, each under a line that starts with the character U+0001.</summary>
    public static string OnGitHub(string before) => Heading().Match(before).Groups[1].Value;
}