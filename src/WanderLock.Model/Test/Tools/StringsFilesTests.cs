using WanderLock.Tools;

namespace WanderLock.Test.Tools;

/// <summary>
/// The parts that <c>tools/ExportStrings.cs</c> and <c>tools/ImportStrings.cs</c> share, in <c>tools/StringsFiles.cs</c>.
/// </summary>
public sealed class StringsFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("WanderLock-strings-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Dictionary<string, StringsEntry> Entries(params (string Key, string Value, string Comment)[] entries) =>
        entries.ToDictionary(e => e.Key, e => new StringsEntry(e.Value, e.Comment));

    private static List<string[]> Rows(params string[][] rows) => [.. rows];

    // ----- CSV -----

    [Fact]
    public void Csv_IsWrittenWithEveryFieldInQuotes()
    {
        Assert.Equal("\"Key\",\"Note\"\r\n\"a\",\"say \"\"hi\"\", once\"\r\n",
            Csv.Write([["Key", "Note"], ["a", "say \"hi\", once"]]).ReplaceLineEndings("\r\n"));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("")]
    [InlineData("a, b; c")]
    [InlineData("say \"hi\"")]
    [InlineData("two\nlines")]
    [InlineData("two\r\nlines")]
    [InlineData(" spaces around ")]
    [InlineData("−52 dBm, 画面復帰")]
    public void Csv_IsReadAsItWasWritten(string field)
    {
        string[][] rows = [["Key", "English"], ["a", field], ["b", "last"]];

        Assert.Equal(rows, Csv.Read(Csv.Write(rows)));
    }

    [Fact]
    public void Csv_WithoutQuotes_IsRead()
    {
        Assert.Equal(Rows(["Key", "English"], ["a", "On"], ["b", ""]), Csv.Read("Key,English\na,On\nb,"));
    }

    [Fact]
    public void Csv_WithSemicolons_IsRead()
    {
        // As Excel saves it in some regions.
        Assert.Equal(Rows(["Key", "English"], ["a", "On, or off"], ["b", "x;y"]),
            Csv.Read("Key;English\r\na;On, or off\r\nb;\"x;y\"\r\n"));
    }

    [Fact]
    public void Csv_WithCommas_KeepsSemicolonsInTheText()
    {
        Assert.Equal(Rows(["Key", "English"], ["a", "On; off"]), Csv.Read("Key,English\na,On; off\n"));
    }

    [Fact]
    public void Csv_EmptyLines_AreLeftOut()
    {
        Assert.Equal(Rows(["Key", "English"], ["a", "On"]), Csv.Read("Key,English\n\na,On\n\n"));
    }

    [Fact]
    public void Csv_WithAnOpenQuote_IsRejected()
    {
        // Otherwise the rest of the file would silently become one field.
        Assert.Throws<FormatException>(() => Csv.Read("Key,English\na,\"On\nb,Off\n"));
    }

    // ----- .resx -----

    [Fact]
    public void Resx_IsReadAsItWasWritten()
    {
        var path = Path.Combine(_folder, "Strings.de.resx");
        var entries = Entries(("a", "Zwei\nZeilen", "en: Two\nlines\n[draft]"), ("b", "<&> \"x\" ", "en: y"), ("c", "Ohne", ""));

        StringsResx.Write(path, entries);

        Assert.Equal(entries, StringsResx.Read(path));
    }

    [Fact]
    public void Resx_IsSortedByKey()
    {
        var path = Path.Combine(_folder, "Strings.de.resx");

        StringsResx.Write(path, Entries(("b", "2", ""), ("a", "1", ""), ("c", "3", "")));

        Assert.Equal(["a", "b", "c"], StringsResx.Read(path).Keys);
    }

    [Fact]
    public void Resx_ThatDoesNotExist_HasNoEntries()
    {
        Assert.Empty(StringsResx.Read(Path.Combine(_folder, "Strings.fr.resx")));
    }

    [Fact]
    public void Resx_OfEveryLanguage_KeepsEveryEntryWhenWrittenAgain()
    {
        // An import must change only the strings it imports.
        var files = Directory.GetFiles(Path.Combine(TestPaths.ModelSource, "Localization"), "Strings.*.resx");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var copy = Path.Combine(_folder, Path.GetFileName(file));

            StringsResx.Write(copy, StringsResx.Read(file));

            Assert.Equal(StringsResx.Read(file), StringsResx.Read(copy));
        }
    }

    // ----- Placeholders and the English a translation was made from -----

    [Theory]
    [InlineData("none", "")]
    [InlineData("{0}", "0")]
    [InlineData("{1} of {0}, {1}", "0,1")]
    [InlineData("{0:N1} and {1,5}", "0,1")]
    [InlineData("{name} {}", "")]
    public void Placeholders_AreListedOnceInOrder(string text, string expected)
    {
        Assert.Equal(expected, Translations.Placeholders(text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEnglishSource_IsReadFromTheComment(bool draft)
    {
        var entry = new StringsEntry("An", Translations.SourceComment("On", draft));

        Assert.Equal("On", Translations.SourceEnglish(entry));
        Assert.Equal(draft, Translations.IsDraft(entry));
    }

    [Fact]
    public void TheEnglishSource_IsRecordedAsTheAppExpectsIt()
    {
        Assert.StartsWith(ResourceStrings.SourceCommentPrefix, Translations.SourceComment("On", draft: false));
    }

    [Fact]
    public void ACommentWithoutASource_HasNoEnglishSource()
    {
        Assert.Empty(Translations.SourceEnglish(new StringsEntry("An", "a note")));
    }

    // ----- Export -----

    [Theory]
    [InlineData("en: On", "done")]
    [InlineData("en: On\n[draft]", "draft")]
    [InlineData("en: Off", "outdated")]
    [InlineData("en: Off\n[draft]", "outdated")]
    [InlineData("en: on", "outdated")]
    [InlineData("", "outdated")]
    public void Export_GivesTheStatusOfATranslation(string comment, string status)
    {
        var row = Assert.Single(Translations.Export(Entries(("a", "On", "A switch")), Entries(("a", "An", comment))));

        Assert.Equal(new ExportRow("a", "On", "An", status, "A switch"), row);
    }

    [Fact]
    public void Export_ListsAStringWithoutATranslation_AsMissing()
    {
        var row = Assert.Single(Translations.Export(Entries(("a", "On", "A switch")), Entries()));

        Assert.Equal(new ExportRow("a", "On", "", "missing", "A switch"), row);
    }

    [Fact]
    public void Export_KeepsTheOrderOfTheEnglishFile()
    {
        var rows = Translations.Export(Entries(("b", "2", ""), ("a", "1", "")), Entries(("a", "eins", "en: 1")));

        Assert.Equal(["b", "a"], rows.Select(row => row.Key));
    }

    // ----- Import -----

    private static readonly string[] Header = ["Key", "English", "Translation", "Status", "Note"];

    [Fact]
    public void Import_SetsTheTranslationAndItsSource()
    {
        var translated = Entries(("b", "Aus", "en: Off"));

        var result = Translations.Import(Rows(Header, ["a", "On", "An", "missing", ""]),
            Entries(("a", "On", ""), ("b", "Off", "")), translated, draft: false);

        Assert.Equal(Entries(("b", "Aus", "en: Off"), ("a", "An", "en: On")), translated);
        Assert.Equal((1, 0, 0), (result.Imported, result.Skipped, result.Outdated));
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("draft", false, true)]
    [InlineData("Draft", false, true)]
    [InlineData("done", false, false)]
    [InlineData("missing", false, false)]
    [InlineData("done", true, true)]
    public void Import_MarksDrafts(string status, bool allAreDrafts, bool expected)
    {
        var translated = Entries();

        Translations.Import(Rows(Header, ["a", "On", "An", status, ""]), Entries(("a", "On", "")), translated, allAreDrafts);

        Assert.Equal(expected, Translations.IsDraft(translated["a"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Import_LeavesAStringWithoutATranslationAsItIs(string translation)
    {
        var translated = Entries(("a", "An", "en: On"));

        var result = Translations.Import(Rows(Header, ["a", "On", translation, "done", ""]),
            Entries(("a", "On", "")), translated, draft: false);

        Assert.Equal(Entries(("a", "An", "en: On")), translated);
        Assert.Equal((0, 0, 0), (result.Imported, result.Skipped, result.Outdated));
    }

    [Theory]
    [InlineData("b", "On {0}", "An {0}")] // unknown key
    [InlineData("a", "On {0}", "An")] // placeholder left out
    [InlineData("a", "On {0}", "An {0} {1}")] // placeholder added
    public void Import_SkipsARowThatCannotBeRight(string key, string english, string translation)
    {
        var translated = Entries();

        var result = Translations.Import(Rows(Header, [key, english, translation, "done", ""]),
            Entries(("a", "On {0}", "")), translated, draft: false);

        Assert.Empty(translated);
        Assert.Equal((0, 1, 0), (result.Imported, result.Skipped, result.Outdated));
        Assert.StartsWith(key + ":", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Import_FromOlderEnglish_ShowsAsOutdatedAfterwards()
    {
        var english = Entries(("a", "On", ""));
        var translated = Entries();

        var result = Translations.Import(Rows(Header, ["a", "Enabled", "An", "done", ""]), english, translated, draft: false);

        Assert.Equal((1, 0, 1), (result.Imported, result.Skipped, result.Outdated));
        Assert.Single(result.Warnings);
        Assert.Equal("outdated", Assert.Single(Translations.Export(english, translated)).Status);
    }

    [Fact]
    public void Import_FindsTheColumnsByName()
    {
        var translated = Entries();

        Translations.Import(Rows(["translation", "KEY", "English"], ["An", "a", "On"]), Entries(("a", "On", "")), translated, draft: false);

        Assert.Equal(Entries(("a", "An", "en: On")), translated);
    }

    [Theory]
    [InlineData("Key")]
    [InlineData("English")]
    [InlineData("Translation")]
    public void Import_WithoutANeededColumn_IsRejected(string column)
    {
        var header = Header.Where(name => name != column).ToArray();

        var error = Assert.Throws<FormatException>(() => Translations.Import(Rows(header), Entries(), Entries(), draft: false));

        Assert.Contains(column, error.Message);
    }

    [Fact]
    public void Import_OfAShortRow_TakesTheMissingFieldsAsEmpty()
    {
        var translated = Entries();

        Translations.Import(Rows(Header, ["a", "On"], ["a", "On", "An"]), Entries(("a", "On", "")), translated, draft: false);

        Assert.Equal(Entries(("a", "An", "en: On")), translated);
    }

    [Fact]
    public void AnExport_ImportedUnchanged_ChangesNothing()
    {
        var english = Entries(("a", "On", "note"), ("b", "Two\nlines; \"x\", {0}", ""), ("c", "New", ""));
        var translated = Entries(("a", "An", "en: On"), ("b", "Zwei\nZeilen; „x“, {0}", "en: Two\nlines; \"x\", {0}\n[draft]"));
        var before = translated.ToDictionary();

        var csv = Csv.Write(ExportRow.Table(Translations.Export(english, translated)));
        Translations.Import(Csv.Read(csv), english, translated, draft: false);

        Assert.Equal(before, translated);
    }
}