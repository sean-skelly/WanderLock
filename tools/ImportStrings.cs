#!/usr/bin/env dotnet
// Brings translations from a CSV file (made by ExportStrings.cs) into the app's Strings.<language>.resx.
//
//     dotnet run tools/ImportStrings.cs -- <file> [--language <language>] [--draft] [--strings <folder>]
//
//     dotnet run tools/ImportStrings.cs -- Strings.fr.csv
//
// For each row with a Translation, it sets that string in src/WanderLock.Model/Lib/Localization/Strings.<language>.resx,
// creating the file for a new language, and records the English it was translated from, so that a later change to the
// English shows as "outdated". Rows with an empty Translation leave the file as it is.
//
// A row is skipped, with a warning, when its key isn't in Strings.resx or its {0}, {1}… placeholders differ from the
// English. Rebuild the app afterwards; the new language is used on PCs whose Windows display language matches, with
// English for anything still missing.
//
//     file          the CSV file: UTF-8, with commas or semicolons (as Excel saves it in some regions)
//     --language    such as de or fr; without it, taken from a file name like Strings.de.csv
//     --draft       marks every imported translation as a draft (a machine or AI translation nobody has checked yet);
//                   without it, a row is a draft only if its Status column says "draft"
//     --strings     the folder with Strings*.resx; the app's own without it
//
#:include StringsFiles.cs

using System.Globalization;
using WanderLock.Tools;

var file = "";
var language = "";
var draft = false;
var folder = Path.Combine(
    AppContext.GetData("EntryPointFileDirectoryPath") as string ?? "tools", "..", "src", "WanderLock.Model", "Lib", "Localization");
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--draft": draft = true; break;
        case "--language" when i + 1 < args.Length: language = args[++i]; break;
        case "--strings" when i + 1 < args.Length: folder = args[++i]; break;
        case ['-', ..]: return Fail($"Unknown or incomplete option: {args[i]}. The top of ImportStrings.cs lists them.");
        default:
            if (file.Length > 0) return Fail("Give one file at a time.");
            file = args[i];
            break;
    }
}
if (!File.Exists(file)) return Fail(file.Length > 0 ? $"No such file: {file}." : "Give the CSV file to import.");

if (language.Length == 0)
{
    if (Path.GetFileName(file).Split('.') is not [var name, { Length: > 0 } fromName, var extension]
        || !name.Equals("Strings", StringComparison.OrdinalIgnoreCase) || !extension.Equals("csv", StringComparison.OrdinalIgnoreCase))
        return Fail("Give --language, or name the file Strings.<language>.csv.");
    language = fromName;
}
try { CultureInfo.GetCultureInfo(language); }
catch (CultureNotFoundException) { return Fail($"Unknown language: {language}."); }

var english = StringsResx.Read(Path.Combine(folder, "Strings.resx"));
if (english.Count == 0) return Fail($"No strings found in {Path.GetFullPath(folder)}.");
var target = Path.Combine(folder, $"Strings.{language}.resx");
var translated = StringsResx.Read(target);

ImportResult result;
try { result = Translations.Import(Csv.Read(File.ReadAllText(file)), english, translated, draft); }
catch (FormatException error) { return Fail(error.Message); }

StringsResx.Write(target, translated);
foreach (var warning in result.Warnings) Console.Error.WriteLine($"Warning: {warning}");
Console.WriteLine($"Strings.{language}.resx: {result.Imported} imported, {result.Skipped} skipped, {result.Outdated} from older English; " +
    $"{translated.Count} of {english.Count} strings translated.");
return 0;

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}