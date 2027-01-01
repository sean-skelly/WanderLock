using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WanderLock.Services;

/// <summary>
/// The settings as they are saved: JSON with one value for each property of <see cref="Settings"/>, by its name. Another
/// version of the app may have saved them, so this keeps what it doesn't know or understand, and gives it back unchanged
/// (docs/requirements/functional/settings.md). Never changed itself: <see cref="With"/> makes a new one.
/// </summary>
internal sealed class SavedSettings
{
    /// <summary>
    /// The format that this version writes, and the newest it knows. It goes up only if an older version would do something
    /// unsafe with the file, such as ignoring a new setting that restricts unlocking. A new setting alone doesn't need it.
    /// </summary>
    private const int KnownFormat = 1;

    private const string Format = "Format";
    private const string SavedBy = "SavedBy";

    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static readonly PropertyInfo[] Properties =
        [.. typeof(Settings).GetProperties().Where(p => p.GetSetMethod() is not null)];

    /// <summary>They are only valid together, so what one of them means can depend on the other.</summary>
    private static readonly string[] SignalLevels = [nameof(Settings.BackRssiThreshold), nameof(Settings.AwayRssiThreshold)];

    /// <summary>Nothing has been saved.</summary>
    public static SavedSettings None { get; } = new(Empty(), new RetiredSettings());

    private readonly OrderedDictionary<string, JsonElement> _values; // by today's names
    private readonly RetiredSettings _retired;

    private SavedSettings(OrderedDictionary<string, JsonElement> values, RetiredSettings retired)
    {
        _values = values;
        _retired = retired;
    }

    /// <exception cref="JsonException">It isn't a JSON object.</exception>
    public static SavedSettings Parse(string json)
    {
        var file = JsonSerializer.Deserialize<JsonElement>(json);
        if (file.ValueKind != JsonValueKind.Object)
            throw new JsonException("The settings aren't a JSON object.");
        var values = Empty();
        foreach (var value in file.EnumerateObject())
            values[value.Name] = value.Value;
        return new SavedSettings(values, RetiredSettings.TakeFrom(values));
    }

    /// <summary>Whether they are in a format that only a newer version knows. Without a format, they are in the first one.</summary>
    public bool NeedNewerVersion => _values.TryGetValue(Format, out var format)
        && !(TryRead<int>(format, out var number) && number <= KnownFormat);

    /// <summary>Whether a version before <paramref name="version"/> saved them; those before 0.3.0 didn't say so.</summary>
    public bool AreFromBefore(string version) =>
        _values.Count > 0
        && AppVersion.TryParse(version, out var current)
        && !(_values.TryGetValue(SavedBy, out var saved) && TryRead<string>(saved, out var name)
            && AppVersion.TryParse(name, out var savedBy) && !savedBy.IsOlderThan(current));

    /// <summary>
    /// What they say. A setting that isn't there has its default, and one that can't be understood falls back to
    /// <see cref="Settings.Fallback"/>.
    /// </summary>
    /// <param name="notUnderstood">The names of those that fell back, in whole or in part.</param>
    public Settings Read(out IReadOnlyList<string> notUnderstood)
    {
        var settings = new Settings();
        var fallback = Settings.Fallback();
        HashSet<string> names = [];
        foreach (var property in Properties)
        {
            if (!_values.TryGetValue(property.Name, out var value))
                continue;
            if (!TryRead(property, value, out var read))
            {
                names.Add(property.Name);
                read ??= property.GetValue(fallback);
            }
            property.SetValue(settings, read);
        }
        _retired.ApplyTo(settings);
        names.UnionWith(settings.ResetInvalidValues());
        if (NeedNewerVersion)
            settings.MarkAsFromNewerVersion();
        notUnderstood = [.. Properties.Select(p => p.Name).Where(names.Contains)];
        return settings;
    }

    /// <summary>
    /// These, changed to say what <paramref name="settings"/> says. Only what differs is replaced, so a value that this
    /// version doesn't understand stays until the setting is changed.
    /// </summary>
    /// <param name="version">This version of the app; empty if unknown.</param>
    public SavedSettings With(Settings settings, string version)
    {
        var values = Empty();
        foreach (var (name, value) in _values)
            values.Add(name, value);
        var saved = new SavedSettings(values, new RetiredSettings()).Read(out _); // without the retired ones, which are not saved again
        var changed = Properties.Where(p => !values.ContainsKey(p.Name) || ToJson(p, saved).GetRawText() != ToJson(p, settings).GetRawText())
            .Select(p => p.Name).ToHashSet();
        if (changed.Overlaps(SignalLevels))
            changed.UnionWith(SignalLevels);

        foreach (var property in Properties.Where(p => changed.Contains(p.Name)))
        {
            values[property.Name] = property.Name switch
            {
                nameof(Settings.MonitoredDevices) => MonitoredDevices(settings),
                nameof(Settings.FollowedDevices) => FollowedDevices(settings),
                _ => ToJson(property, settings),
            };
        }

        values.Remove(Format);
        values.Remove(SavedBy);
        values.Insert(0, Format, JsonSerializer.SerializeToElement(KnownFormat));
        if (version.Length > 0)
            values.Insert(1, SavedBy, JsonSerializer.SerializeToElement(version));
        return new SavedSettings(values, new RetiredSettings());
    }

    public string ToJson() => JsonSerializer.Serialize(_values, WriteOptions);

    private static OrderedDictionary<string, JsonElement> Empty() => [with(StringComparer.OrdinalIgnoreCase)];

    private static JsonElement ToJson(PropertyInfo property, Settings settings) =>
        JsonSerializer.SerializeToElement(property.GetValue(settings), property.PropertyType);

    // ----- Devices: each entry counts on its own -----

    /// <summary>The chosen devices, and the entries that this version doesn't understand.</summary>
    private JsonElement MonitoredDevices(Settings settings) => JsonSerializer.SerializeToElement(
        settings.MonitoredDevices.Select(d => JsonSerializer.SerializeToElement(d))
            .Concat(Entries<Guid>(nameof(Settings.MonitoredDevices), _ => true).NotUnderstood));

    /// <summary>The same for the devices followed by name, each with what this version doesn't know about it.</summary>
    private JsonElement FollowedDevices(Settings settings)
    {
        var (understood, notUnderstood) = Entries<FollowedDevice>(nameof(Settings.FollowedDevices), IsUsable);
        return JsonSerializer.SerializeToElement(settings.FollowedDevices.Select(device =>
        {
            var entry = JsonSerializer.SerializeToNode(device, ReadOptions)!.AsObject();
            foreach (var (_, json) in understood.Where(u => u.Value.Name == device.Name))
            {
                foreach (var more in json.EnumerateObject().Where(more => !entry.ContainsKey(more.Name)))
                    entry[more.Name] = JsonNode.Parse(more.Value.GetRawText());
            }
            return JsonSerializer.SerializeToElement(entry);
        }).Concat(notUnderstood));
    }

    private (List<(T Value, JsonElement Json)> Understood, List<JsonElement> NotUnderstood) Entries<T>(string name, Func<T, bool> isUsable) =>
        _values.TryGetValue(name, out var list) ? Entries(list, isUsable) : ([], []);

    private static (List<(T Value, JsonElement Json)> Understood, List<JsonElement> NotUnderstood) Entries<T>(JsonElement list, Func<T, bool> isUsable)
    {
        List<(T, JsonElement)> understood = [];
        List<JsonElement> notUnderstood = [];
        if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in list.EnumerateArray())
            {
                if (TryRead<T>(entry, out var value) && isUsable(value))
                    understood.Add((value, entry));
                else
                    notUnderstood.Add(entry);
            }
        }
        return (understood, notUnderstood);
    }

    private static bool IsUsable(FollowedDevice device) => !string.IsNullOrWhiteSpace(device.Name);

    // ----- Reading one value -----

    /// <param name="read">What is understood of it; null if that is nothing, or if the setting is none.</param>
    /// <returns>Whether all of it is understood.</returns>
    private static bool TryRead(PropertyInfo property, JsonElement value, out object? read)
    {
        switch (property.Name)
        {
            case nameof(Settings.MonitoredDevices):
                var (monitored, otherMonitored) = Entries<Guid>(value, _ => true);
                read = monitored.Select(d => d.Value).ToHashSet();
                return value.ValueKind == JsonValueKind.Array && otherMonitored.Count == 0;
            case nameof(Settings.FollowedDevices):
                var (followed, otherFollowed) = Entries<FollowedDevice>(value, IsUsable);
                read = followed.Select(d => d.Value).ToList();
                return value.ValueKind == JsonValueKind.Array && otherFollowed.Count == 0;
        }

        if (!TryRead(value, property.PropertyType, out read))
            return false;
        if (read is PendingUpdate { Version: null } or PendingUpdate { ReleaseUrl: null })
            read = null; // the next check finds it again
        return read is not null || (value.ValueKind == JsonValueKind.Null && MayBeNone(property));
    }

    private static bool MayBeNone(PropertyInfo property) =>
        new NullabilityInfoContext().Create(property).WriteState == NullabilityState.Nullable;

    /// <summary>False if it isn't a <typeparamref name="T"/>, or is null.</summary>
    internal static bool TryRead<T>(JsonElement value, [NotNullWhen(true)] out T? read)
    {
        var isRead = TryRead(value, typeof(T), out var result) && result is not null;
        read = isRead ? (T)result! : default;
        return isRead;
    }

    private static bool TryRead(JsonElement value, Type type, out object? read)
    {
        try
        {
            read = value.Deserialize(type, ReadOptions);
            return true;
        }
        catch (JsonException)
        {
            read = null;
            return false;
        }
    }
}
