// What ExportStrings.cs and ImportStrings.cs share: the app's string files (src/WanderLock.Model/Lib/Localization/
// Strings*.resx), the CSV files for translators, and the state of a translation. Not a script of its own. Its tests are
// in src/WanderLock.Model/Test/Tools.

using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WanderLock.Tools;

/// <summary>A string in a .resx file. The comment is empty if it has none.</summary>
internal sealed record StringsEntry(string Value, string Comment);

/// <summary>Reads and writes the app's string files.</summary>
internal static class StringsResx
{
    /// <summary>The entries by key, in the file's order; none if there is no such file.</summary>
    public static Dictionary<string, StringsEntry> Read(string path) =>
        !File.Exists(path)
            ? []
            : XDocument.Load(path, LoadOptions.PreserveWhitespace).Root!.Elements("data").ToDictionary(
                data => (string)data.Attribute("name")!,
                data => new StringsEntry((string?)data.Element("value") ?? "", (string?)data.Element("comment") ?? ""));

    /// <summary>Writes the entries sorted by key, as a standard .resx file.</summary>
    public static void Write(string path, IReadOnlyDictionary<string, StringsEntry> entries)
    {
        const string Forms = "System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
        (string Name, string Value)[] headers =
        [
            ("resmimetype", "text/microsoft-resx"),
            ("version", "2.0"),
            ("reader", $"System.Resources.ResXResourceReader, {Forms}"),
            ("writer", $"System.Resources.ResXResourceWriter, {Forms}"),
        ];

        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true) };
        using var writer = XmlWriter.Create(path, settings);
        writer.WriteStartDocument();
        writer.WriteStartElement("root");
        foreach (var (name, value) in headers)
        {
            writer.WriteStartElement("resheader");
            writer.WriteAttributeString("name", name);
            writer.WriteElementString("value", value);
            writer.WriteEndElement();
        }
        // The same order on every PC, whatever its language.
        foreach (var (key, entry) in entries.OrderBy(entry => entry.Key, StringComparer.InvariantCultureIgnoreCase))
        {
            writer.WriteStartElement("data");
            writer.WriteAttributeString("name", key);
            writer.WriteAttributeString("xml", "space", null, "preserve");
            writer.WriteElementString("value", entry.Value);
            if (entry.Comment.Length > 0) writer.WriteElementString("comment", entry.Comment);
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }
}

/// <summary>Reads and writes CSV files, which .NET has nothing built in for.</summary>
internal static class Csv
{
    /// <summary>Commas between the fields, and every field in quotes.</summary>
    public static string Write(IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder();
        foreach (var row in rows)
            text.AppendJoin(',', row.Select(field => $"\"{field.Replace("\"", "\"\"")}\"")).AppendLine();
        return text.ToString();
    }

    /// <summary>
    /// The rows, without empty lines. Between the fields are commas, or semicolons, as Excel saves it in some regions:
    /// then the first line has semicolons and no comma.
    /// </summary>
    public static List<string[]> Read(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var separator = firstLine.Contains(';') && !firstLine.Contains(',') ? ';' : ',';

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') field.Append(text[++i]);
                else inQuotes = false;
            }
            else if (c == '"') inQuotes = true;
            else if (c == separator) EndField();
            else if (c == '\n') EndRow();
            else if (c != '\r' || i + 1 == text.Length || text[i + 1] != '\n') field.Append(c);
        }
        if (inQuotes) throw new FormatException("The CSV ends inside a quoted field: a closing quote is missing.");
        EndRow();
        return rows;

        void EndField()
        {
            row.Add(field.ToString());
            field.Clear();
        }

        void EndRow()
        {
            EndField();
            if (row is not [""]) rows.Add([.. row]);
            row.Clear();
        }
    }
}

/// <summary>One string for the translator.</summary>
internal sealed record ExportRow(string Key, string English, string Translation, string Status, string Note)
{
    /// <summary>The rows as the fields of a CSV file, under a line with the columns' names.</summary>
    public static IEnumerable<string[]> Table(IEnumerable<ExportRow> rows) =>
        rows.Select(row => new[] { row.Key, row.English, row.Translation, row.Status, row.Note })
            .Prepend([nameof(Key), nameof(English), nameof(Translation), nameof(Status), nameof(Note)]);
}

/// <summary>What an import did, and what the translator should know about.</summary>
internal sealed record ImportResult(int Imported, int Skipped, int Outdated, IReadOnlyList<string> Warnings);

/// <summary>The state of each translation, and moving translations to and from the rows of a CSV file.</summary>
internal static partial class Translations
{
    public const string Missing = "missing";
    public const string OutdatedStatus = "outdated";
    public const string Draft = "draft";
    public const string Done = "done";

    /// <summary>A translation's comment records the English it was made from, after this (ResourceStrings.SourceCommentPrefix).</summary>
    private const string SourcePrefix = "en: ";

    /// <summary>Ends the comment of a machine or AI translation that no speaker of the language has checked yet.</summary>
    private const string DraftMarker = "\n[draft]";

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    /// <summary>The {0}, {1}… in a text, sorted, as one string for comparison.</summary>
    public static string Placeholders(string text) =>
        string.Join(',', Placeholder().Matches(text).Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));

    public static string SourceComment(string english, bool draft) => SourcePrefix + english + (draft ? DraftMarker : "");

    public static bool IsDraft(StringsEntry entry) => entry.Comment.EndsWith(DraftMarker, StringComparison.Ordinal);

    /// <summary>The English that a translation was made from; empty if it isn't recorded.</summary>
    public static string SourceEnglish(StringsEntry entry) =>
        !entry.Comment.StartsWith(SourcePrefix, StringComparison.Ordinal)
            ? ""
            : entry.Comment[SourcePrefix.Length..^(IsDraft(entry) ? DraftMarker.Length : 0)];

    /// <summary>A row for every English string, in the order of the English file.</summary>
    public static List<ExportRow> Export(
        IReadOnlyDictionary<string, StringsEntry> english, IReadOnlyDictionary<string, StringsEntry> translated) =>
        [.. english.Select(source => translated.TryGetValue(source.Key, out var entry)
            ? new ExportRow(source.Key, source.Value.Value, entry.Value, Status(source.Value.Value, entry), source.Value.Comment)
            : new ExportRow(source.Key, source.Value.Value, "", Missing, source.Value.Comment))];

    private static string Status(string english, StringsEntry entry) =>
        SourceEnglish(entry) != english ? OutdatedStatus : IsDraft(entry) ? Draft : Done;

    /// <summary>
    /// Puts the translations of a CSV file into <paramref name="translated"/>. Skips a row with an unknown key or other
    /// placeholders than the English, and leaves a string without a translation as it is.
    /// </summary>
    /// <param name="draft">Every row is a draft, whatever its status says.</param>
    public static ImportResult Import(IReadOnlyList<string[]> csv, IReadOnlyDictionary<string, StringsEntry> english,
        Dictionary<string, StringsEntry> translated, bool draft)
    {
        var header = csv.Count > 0 ? csv[0] : [];
        int Column(string name) => Array.FindIndex(header, column => column.Equals(name, StringComparison.OrdinalIgnoreCase));
        int NeededColumn(string name) => Column(name) is >= 0 and var i ? i : throw new FormatException($"The CSV has no '{name}' column.");
        var (keys, sources, translations) = (NeededColumn("Key"), NeededColumn("English"), NeededColumn("Translation"));
        var states = Column("Status");

        var warnings = new List<string>();
        var (imported, skipped, outdated) = (0, 0, 0);
        foreach (var row in csv.Skip(1))
        {
            string Field(int column) => column >= 0 && column < row.Length ? row[column] : "";
            var (key, source, translation) = (Field(keys), Field(sources), Field(translations));
            if (string.IsNullOrWhiteSpace(translation)) continue;

            if (!english.TryGetValue(key, out var current))
            {
                warnings.Add($"{key}: not in Strings.resx; skipped.");
                skipped++;
                continue;
            }
            if (Placeholders(translation) != Placeholders(current.Value))
            {
                warnings.Add($"{key}: placeholders of \"{translation}\" don't match \"{current.Value}\"; skipped.");
                skipped++;
                continue;
            }
            if (source != current.Value)
            {
                warnings.Add($"{key}: the English has changed since the export; imported, but it will show as outdated.");
                outdated++;
            }

            // Records the English the translator saw, so that a later change to it shows as outdated.
            var isDraft = draft || Field(states).Equals(Draft, StringComparison.OrdinalIgnoreCase);
            translated[key] = new StringsEntry(translation, SourceComment(source, isDraft));
            imported++;
        }
        return new ImportResult(imported, skipped, outdated, warnings);
    }
}