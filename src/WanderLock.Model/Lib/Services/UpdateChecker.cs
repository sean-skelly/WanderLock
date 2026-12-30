using System.Text.Json;
using System.Text.RegularExpressions;

namespace WanderLock.Services;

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
    private readonly IReadOnlyList<string> _downloadTypes;
    private readonly Func<DateTimeOffset> _now;
    private readonly IToastNotifier _toasts;
    private readonly IStrings _strings;
    private readonly ILog _log;
    private bool _notified;

    /// <param name="currentVersion">This app's version, e.g. "1.2.0".</param>
    /// <param name="downloadTypes">The files this system can install, the best first: ".exe", ".msi".</param>
    /// <param name="log">Told about a check that failed: an automatic one shows nothing.</param>
    /// <param name="enabled">False while the releases can't be read (DECISIONS.md 11: the repository is private).</param>
    public UpdateChecker(IReleaseSource source, ISettingsService settings, string currentVersion,
        IReadOnlyList<string> downloadTypes, Func<DateTimeOffset> now, IToastNotifier toasts, IStrings strings, ILog log, bool enabled = true)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        CurrentVersion = currentVersion ?? throw new ArgumentNullException(nameof(currentVersion));
        _downloadTypes = downloadTypes ?? throw new ArgumentNullException(nameof(downloadTypes));
        _now = now ?? throw new ArgumentNullException(nameof(now));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _strings = strings ?? throw new ArgumentNullException(nameof(strings));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        IsEnabled = enabled;

        // The remembered update has been installed.
        if (_settings.Settings.PendingUpdate is { } pending && !IsNewer(pending.Version, CurrentVersion))
            SetPending(null);
    }

    /// <summary>False when update checks are switched off for this build; the menu then hides them.</summary>
    public bool IsEnabled { get; }

    public string CurrentVersion { get; }

    /// <summary>A newer release found earlier, while automatic checks are on (macOS <c>pendingUpdate()</c>).</summary>
    public PendingUpdate? PendingUpdate =>
        _settings.Settings.AutoCheckUpdates && _settings.Settings.PendingUpdate is { } pending
            && IsNewer(pending.Version, CurrentVersion)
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
            SetPending(new PendingUpdate(result.Version!, result.DownloadUrl?.OriginalString, result.ReleaseUrl!.OriginalString));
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
        // A last check in the future means the clock was ahead then: it doesn't count.
        if (_settings.Settings.LastUpdateCheck is { } last && _now() - last is var since
            && since >= TimeSpan.Zero && since < Interval)
            return;

        var result = await CheckNowAsync(cancellationToken);
        if (result.Status == UpdateCheckStatus.Available && !_notified)
        {
            _notified = true;
            _toasts.Show(ToastTag, AppInfo.Name, _strings[Text.NotificationUpdateAvailable]);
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
            if (!cancellationToken.IsCancellationRequested) // the app is stopping: no problem
                _log.Problem("The update check failed", ex);
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: ex.Message);
        }

        if (ParseRelease(json) is not { } release)
        {
            _log.Info($"The update check failed: the answer isn't a release");
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: _strings[Text.UpdateInvalidResponse]);
        }

        _settings.Change(s => s.LastUpdateCheck = _now());
        var isNewer = IsNewer(release.Version, CurrentVersion);
        _log.Info($"Update check: {(isNewer ? $"{release.Version} is available" : "this version is up to date")}");
        return isNewer
            ? new UpdateCheckResult(UpdateCheckStatus.Available, release.Version, PickDownload(release.Assets, _downloadTypes), release.ReleaseUrl)
            : new UpdateCheckResult(UpdateCheckStatus.UpToDate, release.Version, ReleaseUrl: release.ReleaseUrl);
    }

    private void SetPending(PendingUpdate? pending)
    {
        if (_settings.Settings.PendingUpdate == pending)
            return;
        _settings.Change(s => s.PendingUpdate = pending); // if it can't be saved, it still applies until the app stops
    }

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
        return url is not null;
    }

    /// <summary>
    /// Read GitHub's release JSON (macOS <c>parseReleaseInfo</c>); null when it isn't a release.
    /// </summary>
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
    /// Whether <paramref name="release"/> is newer than <paramref name="current"/>, comparing only the version
    /// number at the start (after an optional "v"): a pre-release or build suffix such as "-beta.2" or "+abc123"
    /// is ignored, so "v1.3.0-beta" is not newer than 1.3.0. A tag without a number is never an update. macOS
    /// treats any different version as an update; here an older one isn't.
    /// </summary>
    public static bool IsNewer(string release, string current) =>
        TryParseVersion(release, out var releaseVersion)
        && TryParseVersion(current, out var currentVersion)
        && releaseVersion > currentVersion;

    private static readonly Regex LeadingVersion = new(@"^[vV]?(\d+(?:\.\d+){0,3})", RegexOptions.CultureInvariant);

    private static bool TryParseVersion(string text, out Version version)
    {
        version = new Version();
        var match = LeadingVersion.Match(text.Trim());
        if (!match.Success || !Version.TryParse(Pad(match.Groups[1].Value), out var parsed))
            return false;
        version = parsed;
        return true;
    }

    /// <summary>
    /// The asset to download (the macOS app picks the .dmg): one of the first type there is, or null.
    /// </summary>
    public static Uri? PickDownload(IEnumerable<ReleaseAsset> assets, IReadOnlyList<string> types)
    {
        var list = assets.ToList();
        foreach (var extension in types)
        {
            if (list.FirstOrDefault(a => a.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) is { } asset)
                return asset.DownloadUrl;
        }
        return null;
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
