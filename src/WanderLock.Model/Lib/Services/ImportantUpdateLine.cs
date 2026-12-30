using System.Text.RegularExpressions;

namespace WanderLock.Services;

/// <summary>
/// The line in a release's notes that marks a security fix, "Important if you have a version before 0.1.2."
/// (docs/requirements/functional/updates.md, UPD-20 to UPD-24). The notes are text from outside the app: only the number
/// is taken from them, and nothing else is kept, logged or shown.
/// </summary>
public static partial class ImportantUpdateLine
{
    /// <summary>What <see cref="Read"/> gives for a line without a readable number: important for every version.</summary>
    public const string Everyone = "every version";

    /// <summary>The words, on a line of their own, and what follows them.</summary>
    [GeneratedRegex(@"^Important\s+if\s+you\s+have\s+a\s+version\s+before\b(.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Words();

    /// <summary>All three numbers, and the period that may end the line.</summary>
    [GeneratedRegex(@"^([0-9]+\.[0-9]+\.[0-9]+)\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex ThreeNumbers();

    /// <summary>
    /// The version before which the update is important: "0.1.2", <see cref="Everyone"/>, or empty without such a line. Of
    /// several lines, the one that is important for the most versions.
    /// </summary>
    public static string Read(string notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        Version? highest = null;
        foreach (var line in notes.Split('\r', '\n'))
        {
            var words = Words().Match(line.Replace("**", "").Replace("__", "").Trim()); // bold type
            if (!words.Success)
                continue;
            var numbers = ThreeNumbers().Match(words.Groups[1].Value.Trim());
            if (!numbers.Success || !Version.TryParse(numbers.Groups[1].Value, out var number))
                return Everyone;
            if (highest is null || number > highest)
                highest = number;
        }
        return highest?.ToString() ?? "";
    }

    /// <summary>
    /// Whether an update is important for <paramref name="version"/>, by what <see cref="Read"/> gave. If in doubt it is: a
    /// false alarm is better than a missed security fix.
    /// </summary>
    public static bool AppliesTo(string importantBefore, string version)
    {
        ArgumentNullException.ThrowIfNull(importantBefore);
        return importantBefore.Length > 0
            && (!AppVersion.TryParse(importantBefore, out var before)
                || !AppVersion.TryParse(version, out var current)
                || current.IsOlderThan(before));
    }
}
