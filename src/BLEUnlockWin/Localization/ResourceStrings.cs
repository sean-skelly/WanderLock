using System.Globalization;
using System.Resources;

namespace BLEUnlockWin.Localization;

/// <summary>
/// UI text from the string files: English in <c>Localization/Strings.resx</c>, each translation in a
/// <c>Strings.&lt;language&gt;.resx</c> beside it, built into a satellite assembly. A missing translation falls back
/// to English. Adding a language needs no code: see <c>tools/Export-Strings.ps1</c> and <c>tools/Import-Strings.ps1</c>.
/// </summary>
public sealed class ResourceStrings : IStrings
{
    /// <summary>Each translated entry's comment starts with this, followed by the English it translates.</summary>
    public const string SourceCommentPrefix = "en: ";

    private static readonly ResourceManager Resources =
        new("BLEUnlockWin.Localization.Strings", typeof(ResourceStrings).Assembly);

    /// <param name="culture">The language; null for the Windows display language (as macOS follows its own).</param>
    public ResourceStrings(CultureInfo? culture = null) => Culture = culture ?? CultureInfo.CurrentUICulture;

    public CultureInfo Culture { get; }

    public string T(string key) =>
        Resources.GetString(key, Culture) is { Length: > 0 } text ? text : key;

    public string T(string key, params object?[] args) => string.Format(Culture, T(key), args);
}
