using BLEUnlockWin.Localization;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace BLEUnlockWin.Tests.Localization;

/// <summary>
/// The UI text lives in <c>Localization/Strings.resx</c> (English) and one <c>Strings.&lt;language&gt;.resx</c>
/// per translation; code asks for it by key with <c>IStrings.T("key")</c>, as the macOS app uses
/// <c>t("key")</c>; the text comes from an injected <see cref="IStrings"/> (<see cref="ResourceStrings"/>). These tests keep the files and the code in step.
/// </summary>
public partial class StringsTests
{
    private static readonly string SourceRoot = TestPaths.AppSource;
    private static readonly string LocalizationFolder = Path.Combine(SourceRoot, "Localization");

    private static Dictionary<string, (string Value, string? Comment)> ReadResx(string path) =>
        XDocument.Load(path).Root!.Elements("data").ToDictionary(
            d => (string)d.Attribute("name")!,
            d => ((string?)d.Element("value") ?? "", (string?)d.Element("comment")));

    private static Dictionary<string, (string Value, string? Comment)> English =>
        ReadResx(Path.Combine(LocalizationFolder, "Strings.resx"));

    private static IEnumerable<string> TranslationFiles =>
        Directory.GetFiles(LocalizationFolder, "Strings.*.resx");

    [GeneratedRegex(@"\bT\(\s*""([a-z0-9_]+)""")]
    private static partial Regex CodeKey();

    [GeneratedRegex(@"\{loc:T\s+([a-z0-9_]+)\s*\}")]
    private static partial Regex XamlKey();

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static HashSet<string> KeysUsedInCode()
    {
        var keys = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(SourceRoot, "*.*", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var regex = file.EndsWith(".cs") ? CodeKey() : file.EndsWith(".xaml") ? XamlKey() : null;
            if (regex is null)
                continue;
            foreach (Match match in regex.Matches(File.ReadAllText(file)))
                keys.Add(match.Groups[1].Value);
        }
        return keys;
    }

    private static SortedSet<string> Placeholders(string text) =>
        new(Placeholder().Matches(text).Select(m => m.Groups[1].Value));

    [Fact]
    public void EveryKeyUsedInCode_HasEnglishText()
    {
        var missing = KeysUsedInCode().Except(English.Keys).Order().ToList();

        Assert.True(missing.Count == 0, "Add to Strings.resx: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryEnglishKey_IsUsedInCode()
    {
        var unused = English.Keys.Except(KeysUsedInCode()).Order().ToList();

        Assert.True(unused.Count == 0, "Unused in code: " + string.Join(", ", unused));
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
                Assert.True(comment?.StartsWith(ResourceStrings.SourceCommentPrefix) == true, $"{Path.GetFileName(file)} {key}: no source comment");
        }
    }

    [Fact]
    public void T_UsesTheTranslation()
    {
        var german = ReadResx(Path.Combine(LocalizationFolder, "Strings.de.resx"));

        Assert.Equal(german["lock_now"].Value, new ResourceStrings(CultureInfo.GetCultureInfo("de-DE")).T("lock_now"));
    }

    [Fact]
    public void T_FallsBackToEnglish_WhenATranslationIsMissing()
    {
        var german = ReadResx(Path.Combine(LocalizationFolder, "Strings.de.resx"));
        var untranslated = English.Keys.First(k => !german.ContainsKey(k));

        Assert.Equal(English[untranslated].Value, new ResourceStrings(CultureInfo.GetCultureInfo("de")).T(untranslated));
    }

    [Fact]
    public void T_UnknownKey_ReturnsTheKey()
    {
        Assert.Equal("no_such_key", new ResourceStrings(CultureInfo.InvariantCulture).T("no_such_key"));
    }

    [Fact]
    public void T_FormatsArguments()
    {
        Assert.Equal(
            string.Format(CultureInfo.InvariantCulture, English["update_available_message"].Value, "v9"),
            TestStrings.English.T("update_available_message", "v9"));
    }

    [Fact]
    public void Culture_DefaultsToTheWindowsDisplayLanguage()
    {
        Assert.Equal(CultureInfo.CurrentUICulture, new ResourceStrings().Culture);
    }

    [Fact]
    public void T_FormatsNumbersForItsLanguage()
    {
        // Swedish writes a negative number with a real minus sign.
        var swedish = new ResourceStrings(CultureInfo.GetCultureInfo("sv-SE"));

        Assert.Contains((-52).ToString(CultureInfo.GetCultureInfo("sv-SE")), swedish.T("signal_smoothed", -52));
    }
}
