using System.Text.Json;
using System.Text.RegularExpressions;

namespace BLEUnlock.Services;

/// <summary>
/// Loads and saves the application settings. The settings file is the full <see cref="BLEUnlock.Settings"/> object
/// serialized as JSON; properties missing from the file keep their default values.
/// </summary>
/// <remarks>
/// Settings change only through <see cref="Change"/>; the paired-device methods use it too, and are here because
/// they encrypt the device's key. <see cref="SettingsBinding"/> applies the changes to the running services.
/// </remarks>
public sealed partial class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly Lock _fileLock = new();
    private readonly string _filePath;
    private readonly ISecretProtector _protector;
    private readonly ILog _log;

    /// <summary>
    /// Default settings file: %APPDATA%\BLEUnlockWin\settings.json
    /// </summary>
    public static string DefaultFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "settings.json");

    /// <summary>
    /// Load the settings file (defaults if missing or unreadable; each invalid value falls back to its default).
    /// </summary>
    /// <param name="filePath">The settings file, usually <see cref="DefaultFilePath"/>.</param>
    /// <param name="protector">Encrypts paired-device keys (DPAPI for the current user in the app).</param>
    /// <param name="log">Told about each change, and about a file or a key that can't be read or saved.</param>
    public SettingsService(string filePath, ISecretProtector protector, ILog log)
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Settings = File.Exists(_filePath) ? LoadSettingsFromFile() : GetDefaultSettings();
    }

    private readonly SingleListener<Action> _listener = new();

    /// <summary>Report each change of the settings (already applied, before saving) to the one listener.</summary>
    public IDisposable Listen(Action settingsChanged) => _listener.Listen(settingsChanged);

    /// <summary>
    /// Get default settings (the defaults are defined once, on <see cref="BLEUnlock.Settings"/>)
    /// </summary>
    public static Settings GetDefaultSettings() => new();

    /// <summary>
    /// Current settings. Treat as read-only: change them with <see cref="Change"/>, which replaces this object.
    /// </summary>
    public Settings Settings { get; private set; }

    /// <summary>
    /// Save a paired device (replacing one with the same identity address), its key encrypted. Reports the
    /// change and is saved immediately.
    /// </summary>
    /// <param name="identityAddress">"AA:BB:CC:DD:EE:FF"</param>
    /// <param name="irk">Its 16-byte Identity Resolving Key, most significant byte first.</param>
    public void AddPairedDevice(string identityAddress, string name, byte[] irk)
    {
        ArgumentNullException.ThrowIfNull(irk);
        if (!IsAddress(identityAddress))
            throw new ArgumentException("Expected an address like AA:BB:CC:DD:EE:FF.", nameof(identityAddress));
        if (irk.Length != ResolvablePrivateAddress.IrkLength)
            throw new ArgumentException("An Identity Resolving Key is 16 bytes.", nameof(irk));

        var device = new PairedDevice(identityAddress.ToUpperInvariant(), name, Convert.ToBase64String(_protector.Protect(irk)));
        Change(s =>
        {
            RemovePaired(s, identityAddress);
            s.PairedDevices.Add(device);
        });
    }

    /// <summary>Forget a paired device. Reports the change and is saved immediately.</summary>
    public void RemovePairedDevice(string identityAddress) => Change(s => RemovePaired(s, identityAddress));

    private static void RemovePaired(Settings settings, string identityAddress) =>
        settings.PairedDevices.RemoveAll(p => p.IdentityAddress.Equals(identityAddress, StringComparison.OrdinalIgnoreCase));

    /// <summary>The devices followed by name, as Bluetooth uses them.</summary>
    public IReadOnlyList<FollowedIdentity> GetFollowedIdentities() =>
        [.. Settings.FollowedDevices.Select(f => new FollowedIdentity(f.Name, f.CompanyId, f.Model))];

    private static bool IsAddress(string value) =>
        AddressPattern().IsMatch(value ?? "");

    /// <summary>A Bluetooth address, AA:BB:CC:DD:EE:FF (either case).</summary>
    [GeneratedRegex("^[0-9A-Fa-f]{2}(:[0-9A-Fa-f]{2}){5}$")]
    private static partial Regex AddressPattern();

    /// <summary>
    /// The paired devices with their keys decrypted. A key that can't be decrypted (for example, a settings
    /// file copied from another account), or isn't a key, is skipped but kept in the file.
    /// </summary>
    public IReadOnlyList<PairedIdentity> GetPairedIdentities()
    {
        var identities = new List<PairedIdentity>();
        foreach (var device in Settings.PairedDevices)
        {
            try
            {
                var irk = _protector.Unprotect(Convert.FromBase64String(device.ProtectedIrk ?? ""));
                if (irk.Length != ResolvablePrivateAddress.IrkLength)
                    throw new FormatException($"It has {irk.Length} bytes instead of {ResolvablePrivateAddress.IrkLength}.");
                identities.Add(new PairedIdentity(device.IdentityAddress, device.Name, irk));
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
            {
                _log.Problem("A paired device's key can't be used, so the device is skipped", ex);
            }
        }
        return identities;
    }

    /// <summary>
    /// Read and deserialize the settings file, falling back to defaults if it is unreadable
    /// </summary>
    private Settings LoadSettingsFromFile()
    {
        try
        {
            string json;
            lock (_fileLock)
            {
                json = File.ReadAllText(_filePath);
            }
            var settings = JsonSerializer.Deserialize<Settings>(json, ReadOptions) ?? GetDefaultSettings();
            settings.MonitoredDevices ??= [];
            settings.PairedDevices ??= [];
            settings.FollowedDevices ??= [];
            RemoveDamagedEntries(settings);
            JsonSerializer.Deserialize<RetiredSettings>(json, ReadOptions)?.ApplyTo(settings);
            settings.ResetInvalidValues();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Problem("The settings file can't be read, so the defaults apply", ex);
            return GetDefaultSettings();
        }
    }

    /// <summary>
    /// Leave out what a damaged or hand-edited file holds but nothing can work with, and keep the rest: falling back to
    /// the defaults would lose every other setting and device
    /// </summary>
    private void RemoveDamagedEntries(Settings settings)
    {
        var damaged = settings.PairedDevices.RemoveAll(p => p is null || !IsAddress(p.IdentityAddress))
            + settings.FollowedDevices.RemoveAll(f => f is null || string.IsNullOrWhiteSpace(f.Name));
        if (settings.PendingUpdate is { Version: null } or { ReleaseUrl: null })
        {
            settings.PendingUpdate = null; // the next check finds it again
            damaged++;
        }
        if (damaged > 0)
            _log.Info($"Damaged entries in the settings file, left out: {damaged}");
    }

    /// <summary>
    /// Save the current settings to file, creating the settings folder if needed
    /// </summary>
    private void Save()
    {
        var json = JsonSerializer.Serialize(Settings, WriteOptions);

        lock (_fileLock)
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(_filePath, json);
        }
    }

    /// <summary>
    /// Change settings: <paramref name="change"/> edits a copy, which is validated, replaces <see cref="Settings"/>,
    /// reports the change and is saved.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    /// <exception cref="IOException">Saving failed; the change is applied but not saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed; the change is applied but not saved.</exception>
    public void Change(Action<Settings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var updated = Settings.Clone();
        change(updated);
        updated.Validate();

        var before = Settings;
        Settings = updated;
        foreach (var changed in SettingsText.Changes(before, updated))
            _log.Info($"Setting changed: {changed}");
        _listener.Current?.Invoke();
        try
        {
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Problem("Saving the settings failed, so they apply only until the app stops", ex);
            throw;
        }
    }
}
