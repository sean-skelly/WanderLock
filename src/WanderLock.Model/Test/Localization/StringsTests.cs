using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WanderLock.Test.Localization;

/// <summary>
/// The UI text lives in <c>Localization/Strings.resx</c> (English, with the macOS app's keys) and one
/// <c>Strings.&lt;language&gt;.resx</c> per translation. Code asks for it with a typed key,
/// <c>strings[Text.WhenAway]</c> or <c>strings.Format(Text.UpdateAvailableMessage, version)</c>, from an injected
/// <see cref="IStrings"/> (<see cref="ResourceStrings"/>). These tests keep the files, <see cref="Text"/> and the
/// code in step.
/// </summary>
public sealed partial class StringsTests
{
    private static readonly string LocalizationFolder = Path.Combine(TestPaths.ModelSource, "Localization");

    /// <summary>The app's code in every project (not the tests): where the text keys must be used.</summary>
    private static IEnumerable<string> CodeFiles() =>
        Directory.EnumerateDirectories(TestPaths.Source)
            .Select(project => Path.Combine(project, "Lib"))
            .Where(Directory.Exists)
            .SelectMany(code => Directory.EnumerateFiles(code, "*.cs", SearchOption.AllDirectories));

    private static Dictionary<string, (string Value, string? Comment)> ReadResx(string path) =>
        XDocument.Load(path).Root!.Elements("data").ToDictionary(
            d => (string)d.Attribute("name")!,
            d => ((string?)d.Element("value") ?? "", (string?)d.Element("comment")));

    private static Dictionary<string, (string Value, string? Comment)> English =>
        ReadResx(Path.Combine(LocalizationFolder, "Strings.resx"));

    private static IEnumerable<string> TranslationFiles =>
        Directory.GetFiles(LocalizationFolder, "Strings.*.resx");

    /// <summary>A use of a key in code: <c>Text.WhenAway</c>.</summary>
    [GeneratedRegex(@"(?<![\w.])Text\.([A-Z]\w*)")]
    private static partial Regex TextReference();

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    /// <summary>Each key in <see cref="Text"/>, by its C# name.</summary>
    private static Dictionary<string, TextKey> TextKeys =>
        typeof(Text).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(TextKey))
            .ToDictionary(f => f.Name, f => (TextKey)f.GetValue(null)!);

    /// <summary>The <see cref="Text"/> members used in the app's code (Text.cs itself aside).</summary>
    private static HashSet<string> TextMembersUsedInCode()
    {
        var used = new HashSet<string>();
        var textFile = Path.Combine(LocalizationFolder, "Text.cs");
        foreach (var file in CodeFiles()
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                              && !string.Equals(f, textFile, StringComparison.OrdinalIgnoreCase)))
        {
            foreach (System.Text.RegularExpressions.Match match in TextReference().Matches(File.ReadAllText(file)))
                used.Add(match.Groups[1].Value);
        }
        return used;
    }

    /// <summary>The C# name for a .resx key: when_away → WhenAway.</summary>
    private static string CSharpName(string key) =>
        string.Concat(key.Split('_').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    private static SortedSet<string> Placeholders(string text) =>
        [with(Placeholder().Matches(text).Select(m => m.Groups[1].Value))];

    [Fact]
    public void EveryTextKey_HasEnglishText()
    {
        var missing = TextKeys.Values.Select(k => k.Name).Except(English.Keys).Order().ToList();

        Assert.True(missing.Count == 0, "Add to Strings.resx: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryEnglishKey_IsInText()
    {
        var missing = English.Keys.Except(TextKeys.Values.Select(k => k.Name)).Order().ToList();

        Assert.True(missing.Count == 0, "Add to Localization/Text.cs: " + string.Join(", ", missing.Select(
            k => $"public static readonly TextKey {CSharpName(k)} = new(\"{k}\");")));
    }

    [Fact]
    public void EachTextKey_IsNamedAfterItsResxKey()
    {
        var misnamed = TextKeys.Where(k => k.Key != CSharpName(k.Value.Name)).Select(k => $"{k.Key} (\"{k.Value.Name}\")").ToList();

        Assert.True(misnamed.Count == 0, "Name each key after its .resx key, when_away → WhenAway: " + string.Join(", ", misnamed));
    }

    [Fact]
    public void EveryTextKey_IsUsedInCode()
    {
        var unused = TextKeys.Keys.Except(TextMembersUsedInCode()).Order().ToList();

        Assert.True(unused.Count == 0, "Unused in code (remove from Text.cs and every Strings*.resx): " + string.Join(", ", unused));
    }

    [Fact]
    public void EnglishText_IsNeverEmpty()
    {
        Assert.DoesNotContain(English, e => string.IsNullOrWhiteSpace(e.Value.Value));
    }

    [Fact]
    public void Translations_ExistForTheMacLanguages()
    {
        var languages = TranslationFiles.Select(f => Path.GetFileName(f).Split('.')[1]).Order().ToList();

        Assert.Equal(["da", "de", "ja", "nb", "sv", "tr", "zh-Hans"], languages);
        Assert.All(languages, l => Assert.NotNull(CultureInfo.GetCultureInfo(l)));
    }

    [Fact]
    public void Translations_OnlyUseEnglishKeys()
    {
        var english = English.Keys.ToHashSet();
        foreach (var file in TranslationFiles)
        {
            var extra = ReadResx(file).Keys.Except(english).ToList();
            Assert.True(extra.Count == 0, $"{Path.GetFileName(file)}: not in Strings.resx: {string.Join(", ", extra)}");
        }
    }

    [Fact]
    public void Translations_KeepTheEnglishPlaceholders()
    {
        var english = English;
        foreach (var file in TranslationFiles)
        {
            foreach (var (key, (value, _)) in ReadResx(file))
            {
                Assert.True(Placeholders(english[key].Value).SetEquals(Placeholders(value)),
                    $"{Path.GetFileName(file)} {key}: \"{value}\" has different placeholders from \"{english[key].Value}\"");
            }
        }
    }

    [Fact]
    public void Translations_RecordTheEnglishTheyWereMadeFrom()
    {
        // The export marks a translation "outdated" when the English has changed since.
        foreach (var file in TranslationFiles)
        {
            foreach (var (key, (_, comment)) in ReadResx(file))
                Assert.True(comment?.StartsWith(ResourceStrings.SourceCommentPrefix), $"{Path.GetFileName(file)} {key}: no source comment");
        }
    }

    [Fact]
    public void Text_UsesTheTranslation()
    {
        var german = ReadResx(Path.Combine(LocalizationFolder, "Strings.de.resx"));

        Assert.Equal(german["when_away"].Value, new ResourceStrings(CultureInfo.GetCultureInfo("de-DE"))[Text.WhenAway]);
    }

    [Fact]
    public void Text_FallsBackToEnglish_WhenATranslationIsMissing()
    {
        // Every shipped language is complete; French has no Strings.fr.resx, so every string falls back.
        Assert.False(File.Exists(Path.Combine(LocalizationFolder, "Strings.fr.resx")), "choose a language without a translation");

        Assert.Equal(English["when_away"].Value, new ResourceStrings(CultureInfo.GetCultureInfo("fr"))[Text.WhenAway]);
    }

    [Fact]
    public void Text_ForAnUnknownKey_IsTheKeysName()
    {
        Assert.Equal("no_such_key", new ResourceStrings(CultureInfo.InvariantCulture)[new TextKey("no_such_key")]);
    }

    [Fact]
    public void Format_FillsInTheArguments()
    {
        Assert.Equal(
            string.Format(CultureInfo.InvariantCulture, English["update_available_message"].Value, "v9"),
            TestStrings.English.Format(Text.UpdateAvailableMessage, "v9"));
    }

    [Fact]
    public void Culture_DefaultsToTheWindowsDisplayLanguage()
    {
        Assert.Equal(CultureInfo.CurrentUICulture, new ResourceStrings().Culture);
    }

    [Fact]
    public void Format_FormatsNumbersForItsLanguage()
    {
        // Swedish writes a negative number with a real minus sign.
        var swedish = new ResourceStrings(CultureInfo.GetCultureInfo("sv-SE"));

        Assert.Contains((-52).ToString(CultureInfo.GetCultureInfo("sv-SE")),
            swedish.Format(Text.MonitorStatusStrongestDetected, 1, 2, -52));
    }
}
