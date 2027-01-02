using System.Text.Json;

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

/// <param name="ImportantBefore">The versions it is important for, as <see cref="ImportantUpdateLine.Read"/> gives them.</param>
public sealed record ReleaseInfo(string Version, Uri ReleaseUrl, IReadOnlyList<ReleaseAsset> Assets, string ImportantBefore = "");

public enum UpdateCheckStatus
{
    Available,
    UpToDate,
    Failed,
}

/// <summary>The outcome of a check (macOS <c>UpdateCheckResult</c>).</summary>
/// <param name="IsImportant">Whether the update shouldn't wait: it fixes a security problem of this version, or this is a beta.</param>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status, string? Version = null, Uri? DownloadUrl = null, Uri? ReleaseUrl = null, string? Error = null, bool IsImportant = false);

/// <summary>
/// Checks GitHub for a newer release, a port of the macOS <c>checkUpdate.swift</c>: automatic checks at most once
/// a day (at startup and after unlock, while "Automatically Check for Updates" is on), a forced check from the
/// menu, one notification per run, and a pending update remembered until that version is installed. New here: an important
/// update is called that, and gets a notification of its own. The rules are in docs/requirements/functional/updates.md.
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
    private readonly Action? _notificationClicked;
    private bool _notified;
    private string? _importantNotified; // the important update the user has been told about in this run

    /// <param name="currentVersion">This app's full version, e.g. "1.2.0" or "1.2.0-beta.1".</param>
    /// <param name="downloadTypes">The files this system can install, the best first: ".exe", ".msi".</param>
    /// <param name="log">Told about a check that failed: an automatic one shows nothing.</param>
    /// <param name="enabled">False for an app without update checks.</param>
    /// <param name="notificationClicked">What a click on the notification does; null for nothing.</param>
    public UpdateChecker(IReleaseSource source, ISettingsService settings, string currentVersion,
        IReadOnlyList<string> downloadTypes, Func<DateTimeOffset> now, IToastNotifier toasts, IStrings strings, ILog log, bool enabled = true,
        Action? notificationClicked = null)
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
        _notificationClicked = notificationClicked;

        // The remembered update has been installed.
        if (_settings.Settings.PendingUpdate is { } pending && !IsNewer(pending.Version, CurrentVersion))
            SetPending(null);
    }

    /// <summary>False when update checks are switched off for this build; the menu then hides them.</summary>
    public bool IsEnabled { get; }

    public string CurrentVersion { get; }

    /// <summary>A newer release found earlier, while automatic checks are on (macOS <c>pendingUpdate()</c>).</summary>
    public PendingUpdate? PendingUpdate =>
        _settings.Settings.CheckForUpdatesAutomatically && _settings.Settings.PendingUpdate is { } pending
            && IsNewer(pending.Version, CurrentVersion)
            ? pending
            : null;

    /// <summary>Whether <see cref="PendingUpdate"/> is there, and important for this version.</summary>
    public bool PendingUpdateIsImportant => PendingUpdate is { } pending && IsImportant(pending.ImportantBefore);

    /// <summary>
    /// The menu's Check for Updates…: always contacts GitHub, remembers or clears the pending update, and
    /// doesn't notify (the caller shows the result).
    /// </summary>
    public Task<UpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken = default) =>
        CheckAsync("Update check (asked for)", cancellationToken);

    /// <param name="what">What the log calls this check.</param>
    private async Task<UpdateCheckResult> CheckAsync(string what, CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await _source.GetLatestReleaseJsonAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            if (!cancellationToken.IsCancellationRequested) // the app is stopping: no problem
                _log.Problem($"{what} failed", ex);
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: ex.Message);
        }

        if (ParseRelease(json) is not { } release)
        {
            _log.Info($"{what} failed: the answer isn't a release");
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: _strings[Text.UpdateInvalidResponse]);
        }

        var isNewer = IsNewer(release.Version, CurrentVersion);
        var isImportant = isNewer && IsImportant(release.ImportantBefore);
        var download = PickDownload(release.Assets, _downloadTypes);
        _settings.Change(s =>
        {
            s.LastUpdateCheck = _now();
            s.PendingUpdate = isNewer
                ? new PendingUpdate(release.Version, download?.OriginalString, release.ReleaseUrl.OriginalString, release.ImportantBefore)
                : null;
        }); // if it can't be saved, it still applies until the app stops
        _log.Info($"{what}: {(isNewer ? $"{release.Version} is available{(isImportant ? ", and important" : "")}" : "this version is up to date")}");
        return isNewer
            ? new UpdateCheckResult(UpdateCheckStatus.Available, release.Version, download, release.ReleaseUrl, IsImportant: isImportant)
            : new UpdateCheckResult(UpdateCheckStatus.UpToDate, release.Version, ReleaseUrl: release.ReleaseUrl);
    }

    /// <summary>
    /// An automatic check (macOS <c>runAutomaticUpdateCheck</c>): only while automatic checks are on, and at most once a
    /// day; failures are silent. It notifies once in this run, and once more for each important update. So it goes on
    /// checking after a notification, unlike the macOS app.
    /// </summary>
    public async Task CheckIfDueAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;
        if (!_settings.Settings.CheckForUpdatesAutomatically)
        {
            SetPending(null);
            return;
        }
        // A last check in the future means the clock was ahead then: it doesn't count.
        if (_settings.Settings.LastUpdateCheck is { } last && _now() - last is var since
            && since >= TimeSpan.Zero && since < Interval)
            return;

        var result = await CheckAsync("Update check (automatic)", cancellationToken);
        if (result.Status != UpdateCheckStatus.Available || (result.IsImportant ? _importantNotified == result.Version : _notified))
            return;
        _notified = true;
        if (result.IsImportant)
            _importantNotified = result.Version;
        _toasts.Show(ToastTag, AppInfo.Name,
            _strings[result.IsImportant ? Text.NotificationImportantUpdateAvailable : Text.NotificationUpdateAvailable],
            _notificationClicked);
    }

    /// <summary>Remove the notification, if it is still there.</summary>
    public void RemoveNotification() => _toasts.Remove(ToastTag);

    /// <summary>
    /// Whether an update shouldn't wait: this version has a security problem that it fixes, or is a beta that a final release
    /// replaces (every release offered is a final one).
    /// </summary>
    private bool IsImportant(string importantBefore) =>
        ImportantUpdateLine.AppliesTo(importantBefore, CurrentVersion)
        || (AppVersion.TryParse(CurrentVersion, out var current) && !current.IsFinal);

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
            var importantBefore = TryGetString(root, "body", out var notes) ? ImportantUpdateLine.Read(notes) : "";
            return new ReleaseInfo(version, releaseUrl, assets, importantBefore);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // or a text with half a character
        {
            return null;
        }
    }

    /// <summary>
    /// Whether to offer <paramref name="release"/> to someone who has <paramref name="current"/>: a final release that is
    /// newer, also than a beta with the same number. A beta is never offered, nor is a tag without a number. macOS treats
    /// any different version as an update; here an older one isn't.
    /// </summary>
    public static bool IsNewer(string release, string current) =>
        AppVersion.TryParse(release, out var releaseVersion)
        && AppVersion.TryParse(current, out var currentVersion)
        && releaseVersion.IsFinal
        && currentVersion.IsOlderThan(releaseVersion);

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

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        value = "";
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
            return false;
        value = property.GetString() ?? "";
        return value.Length > 0;
    }
}
