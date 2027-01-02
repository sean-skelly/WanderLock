#!/usr/bin/env dotnet
// Lists the app's UI strings for translators: one CSV file per language.
//
//     dotnet run tools/ExportStrings.cs -- [language…] [--to-do] [--output <folder>] [--strings <folder>]
//
//     dotnet run tools/ExportStrings.cs -- fr         starts a French translation: every string is missing
//     dotnet run tools/ExportStrings.cs -- --to-do    what still needs work, in every language
//
// It reads src/WanderLock.Model/Lib/Localization/Strings.resx (English) and Strings.<language>.resx, and writes
// Strings.<language>.csv with one row per English string:
//
//     Key          the string's key (don't change it)
//     English      the English text
//     Translation  the current translation; fill in or correct this column
//     Status       missing  - not translated yet (the app shows English)
//                  outdated - the English has changed since it was translated
//                  draft    - a machine or AI translation nobody has checked yet; correct it if needed and change the
//                             status to done
//                  done     - translated from the current English and checked
//     Note         where the string appears and what {0}, {1}… stand for
//
// Keep {0}, {1}… in the translation; the import rejects a translation whose placeholders differ. Edit the CSV in Excel
// (save as "CSV UTF-8") or any text editor, then run ImportStrings.cs.
//
//     language     one or more, such as de, fr or zh-Hans; without any, every language that has a Strings.<language>.resx
//     --to-do      only the strings that are missing, outdated or drafts
//     --output     where to write the CSV files; the current folder without it
//     --strings    the folder with Strings*.resx; the app's own without it
//
#:include StringsFiles.cs

using System.Globalization;
using System.Text;
using WanderLock.Tools;

var languages = new List<string>();
var toDo = false;
var output = ".";
var folder = Path.Combine(
    AppContext.GetData("EntryPointFileDirectoryPath") as string ?? "tools", "..", "src", "WanderLock.Model", "Lib", "Localization");
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--to-do": toDo = true; break;
        case "--output" when i + 1 < args.Length: output = args[++i]; break;
        case "--strings" when i + 1 < args.Length: folder = args[++i]; break;
        case ['-', ..]: return Fail($"Unknown or incomplete option: {args[i]}. The top of ExportStrings.cs lists them.");
        default: languages.Add(args[i]); break;
    }
}

var english = StringsResx.Read(Path.Combine(folder, "Strings.resx"));
if (english.Count == 0) return Fail($"No strings found in {Path.GetFullPath(folder)}.");
if (languages.Count == 0)
    languages.AddRange(Directory.GetFiles(folder, "Strings.*.resx").Select(file => Path.GetFileName(file).Split('.')[1]).Order(StringComparer.OrdinalIgnoreCase));
foreach (var language in languages)
{
    try { CultureInfo.GetCultureInfo(language); }
    catch (CultureNotFoundException) { return Fail($"Unknown language: {language}."); }
}

Directory.CreateDirectory(output);
Console.WriteLine($"{"Language",-10}{"Done",6}{"Outdated",10}{"Draft",7}{"Missing",9}  File");
foreach (var language in languages)
{
    var rows = Translations.Export(english, StringsResx.Read(Path.Combine(folder, $"Strings.{language}.resx")));
    var path = Path.GetFullPath(Path.Combine(output, $"Strings.{language}.csv"));
    var written = rows.Where(row => !toDo || row.Status != Translations.Done);
    File.WriteAllText(path, Csv.Write(ExportRow.Table(written)), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)); // for Excel

    int Count(string status) => rows.Count(row => row.Status == status);
    Console.WriteLine($"{language,-10}{Count(Translations.Done),6}{Count(Translations.OutdatedStatus),10}" +
        $"{Count(Translations.Draft),7}{Count(Translations.Missing),9}  {path}");
}
return 0;

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}