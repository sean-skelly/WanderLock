using System.IO;
using System.Net.Http;
using System.Text.Json;

using BLEUnlockWin.Localization;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Where the latest release comes from: the GitHub releases API in the app.
/// </summary>
public interface IReleaseSource
{
    /// <summary>The JSON of the latest release (GitHub's <c>releases/latest</c>).</summary>
    Task<string> GetLatestReleaseJsonAsync(CancellationToken cancellationToken = default);
}

public sealed record ReleaseAsset(string Name, Uri DownloadUrl);

public sealed record ReleaseInfo(string Version, Uri ReleaseUrl, IReadOnlyList<ReleaseAsset> Assets);

public enum UpdateCheckStatus
{
    Available,
    UpToDate,
    Failed,
}

/// <summary>The outcome of a check (macOS <c>UpdateCheckResult</c>).</summary>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status, string? Version = null, Uri? DownloadUrl = null, Uri? ReleaseUrl = null, string? Error = null);

/// <summary>
/// Checks GitHub for a newer release, a port of the macOS <c>checkUpdate.swift</c>: automatic checks at most once
/// a day (at startup and after unlock, while "Automatically Check for Updates" is on), a forced check from the
/// menu, one notification per run, and a pending update remembered until that version is installed.
/// </summary>
public sealed class UpdateChecker
{
    public const string ToastTag = "update";

    /// <summary>How often automatic checks contact GitHub (macOS INTERVAL).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private readonly IReleaseSource _source;
    private readonly ISettingsService _settings;
    private readonly string _currentVersion;
    private readonly Func<DateTimeOffset> _now;
    private readonly IToastNotifier _toasts;
    private readonly IStrings _strings;
    private bool _notified;

    /// <param name="currentVersion">This app's version, e.g. "1.2.0".</param>
    /// <param name="enabled">False while the releases can't be read (PLAN §6 decision 11: the repository is private).</param>
    public UpdateChecker(IReleaseSource source, ISettingsService settings, string currentVersion,
        Func<DateTimeOffset> now, IToastNotifier toasts, IStrings strings, bool enabled = true)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _currentVersion = currentVersion ?? throw new ArgumentNullException(nameof(currentVersion));
        _now = now ?? throw new ArgumentNullException(nameof(now));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        IsEnabled = enabled;

        // The remembered update has been installed.
        if (_settings.Settings.PendingUpdate is { } pending && !IsNewer(pending.Version, _currentVersion))
            SetPending(null);
    }

    /// <summary>Raised when <see cref="PendingUpdate"/> may have changed.</summary>
    public event EventHandler? PendingUpdateChanged;

    /// <summary>False when update checks are switched off for this build; the menu then hides them.</summary>
    public bool IsEnabled { get; }

    public string CurrentVersion => _currentVersion;

    /// <summary>A newer release found earlier, while automatic checks are on (macOS <c>pendingUpdate()</c>).</summary>
    public PendingUpdate? PendingUpdate =>
        _settings.Settings.AutoCheckUpdates && _settings.Settings.PendingUpdate is { } pending
            && IsNewer(pending.Version, _currentVersion)
            ? pending
            : null;

    /// <summary>
    /// The menu's Check for Updates…: always contacts GitHub, remembers or clears the pending update, and
    /// doesn't notify (the caller shows the result).
    /// </summary>
    public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken = default)
    {
        var result = await CheckAsync(cancellationToken);
        if (result.Status == UpdateCheckStatus.Available)
            SetPending(new PendingUpdate(result.Version!, result.DownloadUrl?.AbsoluteString(), result.ReleaseUrl!.AbsoluteString()));
        else if (result.Status == UpdateCheckStatus.UpToDate)
            SetPending(null);
        return result;
    }

    /// <summary>
    /// An automatic check (macOS <c>runAutomaticUpdateCheck</c>): only while automatic checks are on, at most
    /// once a day and until one notification has been shown in this run; failures are silent.
    /// </summary>
    public async Task CheckIfDueAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;
        if (!_settings.Settings.AutoCheckUpdates)
        {
            SetPending(null);
            return;
        }
        if (_notified)
            return;
        if (_settings.Settings.LastUpdateCheck is { } last && _now() - last < Interval)
            return;

        var result = await CheckNowAsync(cancellationToken);
        if (result.Status == UpdateCheckStatus.Available && !_notified)
        {
            _notified = true;
            _toasts.Show(ToastTag, "BLE Unlock Win", _strings.T("notification_update_available"));
        }
    }

    private async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await _source.GetLatestReleaseJsonAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: ex.Message);
        }

        if (ParseRelease(json) is not { } release)
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: _strings.T("update_invalid_response"));

        _settings.Change(s => s.LastUpdateCheck = _now());
        return IsNewer(release.Version, _currentVersion)
            ? new UpdateCheckResult(UpdateCheckStatus.Available, release.Version, PickDownload(release.Assets), release.ReleaseUrl)
            : new UpdateCheckResult(UpdateCheckStatus.UpToDate, release.Version, ReleaseUrl: release.ReleaseUrl);
    }

    private void SetPending(PendingUpdate? pending)
    {
        if (_settings.Settings.PendingUpdate == pending)
            return;
        _settings.Change(s => s.PendingUpdate = pending);
        PendingUpdateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Read GitHub's release JSON (macOS <c>parseReleaseInfo</c>); null when it isn't a release.
    /// </summary>
    /// <summary>
    /// Links from the response are opened with the shell, so only GitHub over HTTPS is followed: a tampered
    /// response or settings file must not open another site, a file or another protocol.
    /// </summary>
    internal static bool TryGitHubUrl(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? url)
    {
        url = Uri.TryCreate(text, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps
            && (parsed.IdnHost.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                || parsed.IdnHost.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase)
                || parsed.IdnHost.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            ? parsed : null;
        return url != null;
    }

    public static ReleaseInfo? ParseRelease(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetString(root, "tag_name", out var version)
                || !TryGetString(root, "html_url", out var html)
                || !TryGitHubUrl(html, out var releaseUrl))
                return null;

            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in list.EnumerateArray())
                {
                    if (asset.ValueKind == JsonValueKind.Object
                        && TryGetString(asset, "name", out var name)
                        && TryGetString(asset, "browser_download_url", out var url)
                        && TryGitHubUrl(url, out var downloadUrl))
                        assets.Add(new ReleaseAsset(name, downloadUrl));
                }
            }
            return new ReleaseInfo(version, releaseUrl, assets);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="release"/> is newer than <paramref name="current"/>, ignoring a leading "v".
    /// macOS treats any different version as an update; here an older release isn't one, unless either side
    /// isn't a version number, where any difference still counts.
    /// </summary>
    public static bool IsNewer(string release, string current)
    {
        var r = Normalize(release);
        var c = Normalize(current);
        if (Version.TryParse(Pad(r), out var releaseVersion) && Version.TryParse(Pad(c), out var currentVersion))
            return releaseVersion > currentVersion;
        return !string.Equals(r, c, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The asset to download (macOS picks the .dmg): an .msi, else an .exe, else a .zip.
    /// </summary>
    public static Uri? PickDownload(IEnumerable<ReleaseAsset> assets)
    {
        var list = assets.ToList();
        foreach (var extension in new[] { ".exe", ".msi", ".zip" }) // the single exe first (PLAN decision 13)
        {
            if (list.FirstOrDefault(a => a.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) is { } asset)
                return asset.DownloadUrl;
        }
        return null;
    }

    private static string Normalize(string version)
    {
        var trimmed = version.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed[1..] : trimmed;
    }

    // "1.2" and "1.2.0" are the same version.
    private static string Pad(string version) => version.Count(ch => ch == '.') switch
    {
        0 => version + ".0.0",
        1 => version + ".0",
        _ => version,
    };

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        value = "";
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
            return false;
        value = property.GetString() ?? "";
        return value.Length > 0;
    }
}

internal static class UriExtensions
{
    /// <summary>The URL as given, without .NET's unescaping in <see cref="Uri.ToString"/>.</summary>
    public static string AbsoluteString(this Uri uri) => uri.OriginalString;
}
