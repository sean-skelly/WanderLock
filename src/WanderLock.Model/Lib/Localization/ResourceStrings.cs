using System.Globalization;
using System.Resources;

namespace WanderLock.Localization;

/// <summary>
/// UI text from the string files: English in <c>Localization/Strings.resx</c>, each translation in a
/// <c>Strings.&lt;language&gt;.resx</c> beside it, built into a satellite assembly. A missing translation falls back
/// to English. Adding a language needs no code: see <c>tools/Export-Strings.ps1</c> and <c>tools/Import-Strings.ps1</c>.
/// </summary>
/// <param name="culture">The language; null for the Windows display language (as macOS follows its own).</param>
public sealed class ResourceStrings(CultureInfo? culture = null) : IStrings
{
    /// <summary>Each translated entry's comment starts with this, followed by the English it translates.</summary>
    public const string SourceCommentPrefix = "en: ";

    private static readonly ResourceManager Resources =
        new("WanderLock.Localization.Strings", typeof(ResourceStrings).Assembly);

    public CultureInfo Culture { get; } = culture ?? CultureInfo.CurrentUICulture;

    public string this[TextKey key] =>
        Resources.GetString(key.Name, Culture) is { Length: > 0 } text ? text : key.Name;

    public string Format(TextKey key, params object?[] args) => string.Format(Culture, this[key], args);
}
