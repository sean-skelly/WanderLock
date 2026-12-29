using System.Globalization;
using System.Reflection;

namespace BLEUnlock.Services;

/// <summary>
/// The settings as text for the log: every switch, number and choice by its name in the settings file, so a new setting
/// is included by itself. Of the devices only how many there are.
/// </summary>
public static class SettingsText
{
    private static readonly PropertyInfo[] Properties = [.. typeof(Settings).GetProperties().Where(IsPlain)];

    /// <summary>All of them: "BackRssiThreshold -60, AwayRssiThreshold -80, …".</summary>
    public static string All(Settings settings) => string.Join(", ", Values(settings).Select(v => $"{v.Name} {v.Value}"));

    /// <summary>Those that differ: "AwayRssiThreshold -70 to -75".</summary>
    public static IReadOnlyList<string> Changes(Settings before, Settings after) =>
    [
        .. Values(before).Zip(Values(after))
            .Where(pair => pair.First.Value != pair.Second.Value)
            .Select(pair => $"{pair.First.Name} {pair.First.Value} to {pair.Second.Value}"),
    ];

    private static IEnumerable<(string Name, string Value)> Values(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var property in Properties)
            yield return (property.Name, Convert.ToString(property.GetValue(settings), CultureInfo.InvariantCulture) is { Length: > 0 } value ? value : "none");
        yield return ("MonitoredDevices", Count(settings.MonitoredDevices));
        yield return ("PairedDevices", Count(settings.PairedDevices));
        yield return ("FollowedDevices", Count(settings.FollowedDevices));
    }

    private static string Count<T>(IReadOnlyCollection<T> items) => items.Count.ToString(CultureInfo.InvariantCulture);

    private static bool IsPlain(PropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return property.CanWrite && (type.IsEnum || type == typeof(bool) || type == typeof(int));
    }
}
