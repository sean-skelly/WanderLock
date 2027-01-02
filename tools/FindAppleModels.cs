// Lists the Apple models that the app has no name for yet.
//
//     dotnet run tools/FindAppleModels.cs
//
// It downloads AppleDB's list of devices (api.appledb.dev) and compares it with the models in
// src/WanderLock.Model/Lib/Bluetooth/AppleModelNames.cs and MacModelNames.cs. Run it after Apple has released new
// devices, then add the missing ones to those files by hand: AppleDB's names can differ from Apple's own.
//
// It changes no files. Left out: what was never released, and what is from before 2012, since few of those devices
// have Bluetooth LE.

using System.Text.Json;
using System.Text.RegularExpressions;

var folder = Path.GetFullPath(Path.Combine(
    AppContext.GetData("EntryPointFileDirectoryPath") as string ?? "tools", "..", "src", "WanderLock.Model", "Lib", "Bluetooth"));
var known = new[] { "AppleModelNames.cs", "MacModelNames.cs" }
    .SelectMany(file => Patterns.Entry().Matches(File.ReadAllText(Path.Combine(folder, file))))
    .Select(entry => entry.Groups["model"].Value)
    .ToHashSet(StringComparer.Ordinal);
if (known.Count == 0)
{
    Console.Error.WriteLine($"No model names found in {folder}. Has their format changed?");
    return 1;
}

using var http = new HttpClient();
using var devices = JsonDocument.Parse(await http.GetStringAsync("https://api.appledb.dev/device/main.json"));
var missing = (
    from device in devices.RootElement.EnumerateArray()
    let released = Texts(device, "released").FirstOrDefault("") // empty if it was never released
    where string.CompareOrdinal(released, "2012") >= 0
    from model in Texts(device, "identifier")
    let parts = Patterns.Model().Match(model)
    where parts.Success && !known.Contains(model)
    orderby parts.Groups["family"].Value, int.Parse(parts.Groups["major"].Value), int.Parse(parts.Groups["minor"].Value)
    select (Model: model, Name: Texts(device, "name").FirstOrDefault(""), Released: released)).ToList();

if (missing.Count == 0)
{
    Console.WriteLine("Nothing is missing: the app has a name for every model in AppleDB's list.");
    return 0;
}

missing.Insert(0, ("Model", "Name", "Released"));
var modelWidth = missing.Max(row => row.Model.Length);
var nameWidth = missing.Max(row => row.Name.Length);
foreach (var (model, name, released) in missing)
    Console.WriteLine($"{model.PadRight(modelWidth)}  {name.PadRight(nameWidth)}  {released}");
return 0;

// AppleDB gives one value as a text, and several as a list.
static IEnumerable<string> Texts(JsonElement device, string property)
{
    if (!device.TryGetProperty(property, out var value)) return [];
    return value.ValueKind switch
    {
        JsonValueKind.Array => value.EnumerateArray().Select(item => item.ToString()),
        JsonValueKind.Null => [],
        _ => [value.ToString()],
    };
}

internal static partial class Patterns
{
    /// <summary>A line of the app's tables: <c>["iPhone14,5"] = "iPhone 13"</c>.</summary>
    [GeneratedRegex("""\["(?<model>[A-Za-z]+\d+,\d+)"\] = """)]
    public static partial Regex Entry();

    /// <summary>The models the app can meet, among everything Apple has made.</summary>
    [GeneratedRegex(@"^(?<family>iPhone|iPad|iPod|Watch|AppleTV|AudioAccessory|i?Mac[A-Za-z]*)(?<major>\d+),(?<minor>\d+)$")]
    public static partial Regex Model();
}
