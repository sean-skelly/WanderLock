using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace WanderLock.Services;

/// <summary>
/// A version of the app: its number, and whether it is a final release or a beta such as "0.1.0-beta.2".
/// </summary>
public sealed partial record AppVersion(Version Number, bool IsFinal)
{
    /// <summary>The number at the start, after an optional "v", and what follows it.</summary>
    [GeneratedRegex(@"^[vV]?([0-9]+(?:\.[0-9]+){0,3})(.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Parts();

    /// <summary>
    /// Read a release's tag or the app's own version. Anything after the number makes it a beta, except "+" and the commit
    /// it was built from. False without a number.
    /// </summary>
    public static bool TryParse(string text, [NotNullWhen(true)] out AppVersion? version)
    {
        ArgumentNullException.ThrowIfNull(text);
        version = null;
        var parts = Parts().Match(text.Trim());
        if (!parts.Success || !Version.TryParse(Pad(parts.Groups[1].Value), out var number))
            return false;
        version = new AppVersion(number, IsFinal: parts.Groups[2].Value is "" or ['+', ..]);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="other"/> is newer. A beta is older than the final release with the same number; two betas
    /// with the same number aren't told apart, as the app never offers one.
    /// </summary>
    public bool IsOlderThan(AppVersion other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Number < other.Number || (Number == other.Number && !IsFinal && other.IsFinal);
    }

    // "1.2" and "1.2.0" are the same version.
    private static string Pad(string number) => number.Count(ch => ch == '.') switch
    {
        0 => number + ".0.0",
        1 => number + ".0",
        _ => number,
    };
}
