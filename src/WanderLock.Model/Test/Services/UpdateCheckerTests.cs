namespace WanderLock.Test.Services;

/// <summary>
/// <see cref="UpdateChecker"/> ports the macOS <c>checkUpdate.swift</c>: a daily automatic check against the
/// latest GitHub release, a forced check from the menu, and a pending update remembered until it is installed.
/// </summary>
public sealed class UpdateCheckerTests
{
    private static readonly string[] DownloadTypes = [".exe", ".msi", ".zip"];
    private const string ReleaseUrl = "https://github.com/owner/repo/releases/tag/v1.3.0";

    private readonly InMemorySettingsStore _store = new();
    private readonly SettingsService _settings;
    private readonly Mock<IReleaseSource> _source = new();
    private readonly Mock<IToastNotifier> _toasts = new();
    private readonly Mock<ILog> _log = new();
    private DateTimeOffset _now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    public UpdateCheckerTests()
    {
        _settings = new SettingsService(_store, NoLog.Instance);
        _settings.Change(s => s.CheckForUpdatesAutomatically = true); // off by default
        Release("v1.3.0");
    }

    private UpdateChecker Create(string currentVersion = "1.2.0", bool enabled = true) =>
        new(_source.Object, _settings, currentVersion, DownloadTypes, () => _now, _toasts.Object, TestStrings.English, _log.Object, enabled);

    private void Release(string tag, params (string Name, string Url)[] assets)
    {
        var assetJson = string.Join(",", assets.Select(a =>
            $$"""{"name":"{{a.Name}}","browser_download_url":"{{a.Url}}"}"""));
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync($$"""{"tag_name":"{{tag}}","html_url":"{{ReleaseUrl}}","assets":[{{assetJson}}]}""");
    }

    /// <summary>A release without downloads, with these notes.</summary>
    private void ReleaseWithNotes(string tag, string notes) =>
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(System.Text.Json.JsonSerializer.Serialize(new { tag_name = tag, html_url = ReleaseUrl, body = notes }));

    private void VerifyToasts(string text, int times) =>
        _toasts.Verify(t => t.Show(UpdateChecker.ToastTag, "WanderLock", text, It.IsAny<Action?>()), Times.Exactly(times));

    // --- The log ---

    [Fact]
    public async Task AFailedCheck_IsLogged()
    {
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("offline"));

        await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        _log.Verify(l => l.Write(LogDetail.Normal, "Update check (asked for) failed: HttpRequestException: offline"), Times.Once);
    }

    [Theory]
    [InlineData("v1.3.0", "Update check (asked for): v1.3.0 is available")]
    [InlineData("v1.2.0", "Update check (asked for): this version is up to date")]
    public async Task ACheckThatWorks_IsLogged(string tag, string expected)
    {
        Release(tag);

        await Create("1.2.0").CheckNowAsync(TestContext.Current.CancellationToken);

        _log.Verify(l => l.Write(LogDetail.Normal, expected), Times.Once);
    }

    [Fact]
    public async Task AnUnreadableAnswer_IsLogged()
    {
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ReturnsAsync("not json");

        await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        _log.Verify(l => l.Write(LogDetail.Normal, "Update check (asked for) failed: the answer isn't a release"), Times.Once);
    }

    [Theory]
    [InlineData(false, "Update check (automatic): v1.3.0 is available")]
    [InlineData(true, "Update check (automatic) failed: HttpRequestException: offline")]
    public async Task AnAutomaticCheck_IsLoggedAsOne(bool isOffline, string expected)
    {
        if (isOffline)
            _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("offline"));

        await Create("1.2.0").CheckIfDueAsync(TestContext.Current.CancellationToken);

        _log.Verify(l => l.Write(LogDetail.Normal, expected), Times.Once);
    }

    [Fact]
    public async Task ACheckStoppedWithTheApp_IsNotAProblem()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TaskCanceledException());

        await Create().CheckNowAsync(stop.Token);

        _log.VerifyNoOtherCalls();
    }

    // --- Parsing ---

    [Fact]
    public void ParseRelease_ReadsTagReleasePageAndAssets()
    {
        var release = UpdateChecker.ParseRelease(
            /*lang=json,strict*/ """{"tag_name":"v2.0","html_url":"https://github.com/owner/repo/r","assets":[{"name":"a.msi","browser_download_url":"https://github.com/owner/repo/a.msi"}]}""");

        Assert.NotNull(release);
        Assert.Equal("v2.0", release.Version);
        Assert.Equal(new Uri("https://github.com/owner/repo/r"), release.ReleaseUrl);
        var asset = Assert.Single(release.Assets);
        Assert.Equal("a.msi", asset.Name);
        Assert.Equal(new Uri("https://github.com/owner/repo/a.msi"), asset.DownloadUrl);
    }

    [Theory]
    [InlineData("http://github.com/owner/repo/releases/tag/v2.0")]
    [InlineData("https://evil.example/releases/tag/v2.0")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("https://github.com.evil.example/r")]
    public void ParseRelease_OnlyTrustsHttpsGitHubLinks(string url)
    {
        // Links from the response are opened with the shell; only GitHub over HTTPS is followed.
        Assert.Null(UpdateChecker.ParseRelease($$"""{"tag_name":"v2.0","html_url":"{{url}}"}"""));

        var release = UpdateChecker.ParseRelease($$"""{"tag_name":"v2.0","html_url":"https://github.com/owner/repo/r","assets":[{"name":"a.exe","browser_download_url":"{{url}}"}]}""");
        Assert.NotNull(release);
        Assert.Empty(release.Assets);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData(/*lang=json,strict*/ """{"html_url":"https://github.com/owner/repo/r"}""")]
    [InlineData(/*lang=json,strict*/ """{"tag_name":"v2.0"}""")]
    [InlineData(/*lang=json,strict*/ """{"tag_name":"v2.0","html_url":"not a url"}""")]
    [InlineData(/*lang=json,strict*/ """{"message":"Not Found"}""")]
    [InlineData(/*lang=json,strict*/ """{"tag_name":"v2.0","html_url":"https://github.com/owner/repo/r","body":"\ud800"}""")] // half a character
    public void ParseRelease_InvalidResponse_ReturnsNull(string json)
    {
        Assert.Null(UpdateChecker.ParseRelease(json));
    }

    [Fact]
    public void ParseRelease_SkipsAssetsWithoutNameOrUrl()
    {
        var release = UpdateChecker.ParseRelease(
            /*lang=json,strict*/ """{"tag_name":"v2.0","html_url":"https://github.com/owner/repo/r","assets":[{"name":"x"},{"browser_download_url":"https://github.com/owner/repo/y"}]}""");

        Assert.NotNull(release);
        Assert.Empty(release.Assets);
    }

    [Theory]
    [InlineData("1.3.0", "1.2.0", true)]
    [InlineData("v1.3.0", "1.2.0", true)]
    [InlineData("V1.3", "1.2.9", true)]
    [InlineData("1.2.0", "1.2.0", false)]
    [InlineData("v1.2", "1.2.0", false)]
    [InlineData("1.1.0", "1.2.0", false)] // an older release is not an update
    [InlineData(" 1.2.0 ", "1.2.0", false)]
    // What follows the number: "-beta.2" makes it a beta, "+abc123" makes no difference.
    [InlineData("v1.3.0-beta.2", "1.2.0", false)] // UPD-6: a beta is never offered
    [InlineData("v1.3.0-beta.3", "1.3.0-beta.2", false)] // not even to someone who has one
    [InlineData("v1.3.0", "1.3.0-beta.2", true)] // UPD-11: the final release of the beta
    [InlineData("v1.2.9", "1.3.0-beta.2", false)]
    [InlineData("v1.3.0-beta.2", "1.3.0", false)] // the beta of the version already installed
    [InlineData("v1.2.0-rc1", "1.3.0", false)] // an older pre-release
    [InlineData("v1.3.0+abc123", "1.3.0", false)]
    [InlineData("1.3beta", "1.3.0", false)]
    [InlineData("v2.0-beta", "1.9.9", false)]
    // A tag without a number is never an update (macOS counts any difference).
    [InlineData("nightly", "1.2.0", false)]
    [InlineData("", "1.2.0", false)]
    [InlineData("v", "1.2.0", false)]
    public void IsNewer_ComparesVersionNumbers(string release, string current, bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsNewer(release, current));
    }

    [Fact]
    public void PickDownload_PrefersTheTypeListedFirst()
    {
        var assets = new[]
        {
            new ReleaseAsset("source.zip", new Uri("https://github.com/owner/repo/source.zip")),
            new ReleaseAsset("WanderLock.exe", new Uri("https://github.com/owner/repo/setup.exe")),
            new ReleaseAsset("WanderLock.msi", new Uri("https://github.com/owner/repo/setup.msi")),
        };

        // DECISIONS.md 13: the single exe is the download.
        Assert.Equal(new Uri("https://github.com/owner/repo/setup.exe"), UpdateChecker.PickDownload(assets, DownloadTypes));
        Assert.Equal(new Uri("https://github.com/owner/repo/setup.msi"), UpdateChecker.PickDownload([assets[0], assets[2]], DownloadTypes));
        Assert.Equal(new Uri("https://github.com/owner/repo/source.zip"), UpdateChecker.PickDownload(assets[..1], DownloadTypes));
        Assert.Null(UpdateChecker.PickDownload([new ReleaseAsset("notes.txt", new Uri("https://github.com/owner/repo/n"))], DownloadTypes));
        Assert.Null(UpdateChecker.PickDownload(assets, [".dmg"])); // nothing for a Mac
    }

    // --- Check for Updates… (forced) ---

    [Fact]
    public async Task CheckNow_NewerRelease_IsAvailableAndRemembered()
    {
        Release("v1.3.0", ("WanderLock.msi", "https://github.com/owner/repo/setup.msi"));
        var checker = Create();

        var result = await checker.CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.Available, result.Status);
        Assert.Equal("v1.3.0", result.Version);
        Assert.Equal(new Uri("https://github.com/owner/repo/setup.msi"), result.DownloadUrl);
        Assert.Equal(new Uri(ReleaseUrl), result.ReleaseUrl);
        Assert.Equal("v1.3.0", checker.PendingUpdate?.Version);
        Assert.Equal(_now, _settings.Settings.LastUpdateCheck);
    }

    [Fact]
    public async Task CheckNow_DoesNotNotify()
    {
        await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        _toasts.Verify(t => t.Show(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Action?>()), Times.Never());
    }

    [Fact]
    public async Task CheckNow_UpToDate_ClearsThePendingUpdate()
    {
        var checker = Create();
        await checker.CheckNowAsync(TestContext.Current.CancellationToken);
        Release("v1.2.0");

        var result = await checker.CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Null(checker.PendingUpdate);
        Assert.Null(_settings.Settings.PendingUpdate);
    }

    [Fact]
    public async Task CheckNow_RunsEvenWhenAutomaticChecksAreOffOrRecent()
    {
        _settings.Change(s => { s.CheckForUpdatesAutomatically = false; s.LastUpdateCheck = _now; });

        var result = await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.Available, result.Status);
    }

    public static TheoryData<Exception> NetworkErrors =>
    [
        new HttpRequestException("No such host"),
        new TaskCanceledException("No such host"), // HttpClient's timeout
        new IOException("No such host"), // the connection dropped while reading
    ];

    [Theory]
    [MemberData(nameof(NetworkErrors), DisableDiscoveryEnumeration = true)] // an exception can't be listed as a test of its own
    public async Task CheckNow_NetworkError_FailsWithTheMessageAndKeepsTheLastCheckTime(Exception error)
    {
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ThrowsAsync(error);

        var result = await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Equal("No such host", result.Error);
        Assert.Null(_settings.Settings.LastUpdateCheck);
    }

    [Fact]
    public async Task CheckNow_InvalidResponse_Fails()
    {
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ReturnsAsync(/*lang=json,strict*/ """{"message":"Not Found"}""");

        var result = await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Equal("Invalid GitHub release response", result.Error);
    }

    // --- Automatic checks ---

    [Fact]
    public async Task CheckIfDue_NotifiesOnce_AndGoesOnChecking() // UPD-7
    {
        var checker = Create();

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);
        _now += TimeSpan.FromDays(2);
        Release("v1.4.0");
        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        Assert.Equal("v1.4.0", checker.PendingUpdate?.Version);
        VerifyToasts("Update is available.", 1);
        // The macOS app stops checking here; this one goes on, as the next update may be important.
        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task TheNotification_IsGivenWhatAClickDoes() // UPD-25
    {
        var clicks = 0;
        Action? onClick = null;
        _toasts.Setup(t => t.Show(UpdateChecker.ToastTag, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Action?>()))
            .Callback<string, string, string, Action?>((_, _, _, clicked) => onClick = clicked);
        var checker = new UpdateChecker(_source.Object, _settings, "1.2.0", DownloadTypes, () => _now, _toasts.Object, TestStrings.English, _log.Object,
            notificationClicked: () => clicks++);

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, clicks);

        onClick?.Invoke();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public async Task CheckIfDue_ByDefault_NeverContactsGitHub() // UPD-1
    {
        var settings = new SettingsService(new InMemorySettingsStore(), NoLog.Instance);
        var checker = new UpdateChecker(_source.Object, settings, "1.2.0", DownloadTypes, () => _now, _toasts.Object, TestStrings.English, _log.Object);

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Never());
    }

    // --- Important updates ---

    private const string Before130 = "**Important if you have a version before 1.3.0.**\r\n\r\n- A fix";

    [Theory]
    [InlineData(Before130, "1.2.0", true)] // UPD-10
    [InlineData("Important if you have a version before 1.2.0.", "1.1.0", true)] // the fix came in a version they skipped
    [InlineData("Important if you have a version before 1.2.0.", "1.2.0", false)]
    [InlineData("Important if you have a version before soon.", "1.2.0", true)]
    [InlineData("- Something new", "1.2.0", false)]
    [InlineData("- Something new", "1.3.0-beta.2", true)] // UPD-11
    [InlineData("- Something new", "1.2.0-beta.1", true)]
    [InlineData("Important if you have a version before 1.1.0.", "1.3.0-beta.2", true)]
    public async Task CheckNow_SaysWhetherTheUpdateIsImportant(string notes, string currentVersion, bool expected)
    {
        ReleaseWithNotes("v1.3.0", notes);
        var checker = Create(currentVersion);

        var result = await checker.CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.Available, result.Status);
        Assert.Equal(expected, result.IsImportant);
        Assert.Equal(expected, checker.PendingUpdateIsImportant);
    }

    [Fact]
    public async Task CheckNow_WithoutAnUpdate_IsNotImportant()
    {
        ReleaseWithNotes("v1.3.0", "Important if you have a version before 9.9.9.");
        var checker = Create("1.3.0");

        var result = await checker.CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.False(result.IsImportant);
        Assert.False(checker.PendingUpdateIsImportant);
    }

    [Fact]
    public async Task TheNotes_AreNeitherSavedNorLogged() // UPD-24
    {
        ReleaseWithNotes("v1.3.0", "Important if you have a version before SECRET.\nSECRET");

        await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain("SECRET", _store.Json);
        _log.Verify(l => l.Write(It.IsAny<LogDetail>(), It.Is<string>(m => m.Contains("SECRET"))), Times.Never());
    }

    [Fact]
    public async Task CheckIfDue_NotifiesOfAnImportantUpdate_InItsOwnWords() // UPD-12
    {
        ReleaseWithNotes("v1.3.0", Before130);

        await Create().CheckIfDueAsync(TestContext.Current.CancellationToken);

        VerifyToasts("An important update is available.", 1);
        _toasts.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CheckIfDue_AnImportantUpdate_GetsItsOwnNotification_AfterAnOrdinaryOne() // UPD-13
    {
        var checker = Create();
        await CheckADayLater("v1.3.0", "- Something new");
        VerifyToasts("Update is available.", 1);

        await CheckADayLater("v1.3.1", "Important if you have a version before 1.3.1.");
        await CheckADayLater("v1.3.1", "Important if you have a version before 1.3.1."); // not repeated
        VerifyToasts("An important update is available.", 1);

        await CheckADayLater("v1.3.2", "Important if you have a version before 1.3.2."); // another one
        await CheckADayLater("v1.4.0", "- Something new"); // ordinary: said already
        VerifyToasts("An important update is available.", 2);
        VerifyToasts("Update is available.", 1);

        async Task CheckADayLater(string tag, string notes)
        {
            _now += TimeSpan.FromDays(1);
            ReleaseWithNotes(tag, notes);
            await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task CheckIfDue_ALineAddedLater_IsNoticed() // the notes can still be corrected after publishing
    {
        var checker = Create();
        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);
        _now += TimeSpan.FromDays(1);
        ReleaseWithNotes("v1.3.0", Before130);

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        Assert.True(checker.PendingUpdateIsImportant);
        VerifyToasts("An important update is available.", 1);
    }

    [Theory]
    [InlineData("1.2.0", true)] // the same version, started again
    [InlineData("1.2.5", false)] // a version with the fix, but not the newest
    public async Task PendingUpdate_AfterARestart_IsImportantForTheVersionThatRuns(string versionNow, bool expected)
    {
        ReleaseWithNotes("v1.3.0", "Important if you have a version before 1.2.5.");
        await Create("1.2.0").CheckNowAsync(TestContext.Current.CancellationToken);

        var restarted = Create(versionNow);

        Assert.Equal("v1.3.0", restarted.PendingUpdate?.Version);
        Assert.Equal(expected, restarted.PendingUpdateIsImportant);
    }

    [Fact]
    public async Task CheckIfDue_WithinADayOfTheLastCheck_DoesNothing()
    {
        _settings.Change(s => s.LastUpdateCheck = _now - TimeSpan.FromHours(23));

        await Create().CheckIfDueAsync(TestContext.Current.CancellationToken);

        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Never());
    }

    [Fact]
    public async Task CheckIfDue_ADayAfterTheLastCheck_Checks()
    {
        _settings.Change(s => s.LastUpdateCheck = _now - TimeSpan.FromHours(24));

        await Create().CheckIfDueAsync(TestContext.Current.CancellationToken);

        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CheckIfDue_ALastCheckInTheFuture_Checks()
    {
        // The clock was ahead at the last check, and has been put right since: don't wait until that date.
        _settings.Change(s => s.LastUpdateCheck = _now + TimeSpan.FromDays(300));

        await Create().CheckIfDueAsync(TestContext.Current.CancellationToken);

        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Once());
        Assert.Equal(_now, _settings.Settings.LastUpdateCheck);
    }

    [Fact]
    public async Task CheckIfDue_AutomaticChecksOff_DoesNothingAndClearsThePendingUpdate()
    {
        var checker = Create();
        await checker.CheckNowAsync(TestContext.Current.CancellationToken);
        _settings.Change(s => s.CheckForUpdatesAutomatically = false);

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        Assert.Null(_settings.Settings.PendingUpdate);
        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task CheckIfDue_Failure_IsSilentAndKeepsThePendingUpdate()
    {
        var checker = Create();
        await checker.CheckNowAsync(TestContext.Current.CancellationToken);
        _now += TimeSpan.FromDays(2);
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("offline"));

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        Assert.Equal("v1.3.0", checker.PendingUpdate?.Version);
        _toasts.Verify(t => t.Show(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Action?>()), Times.Never());
    }

    [Fact]
    public async Task CheckIfDue_WhenDisabled_NeverContactsGitHub()
    {
        var checker = Create(enabled: false);

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        Assert.False(checker.IsEnabled);
        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Never());
    }

    // --- Settings that can't be saved: only logged, by the settings service ---

    [Fact]
    public async Task AtStartup_AnInstalledUpdateIsForgotten_EvenIfThatCantBeSaved()
    {
        await Create("1.2.0").CheckNowAsync(TestContext.Current.CancellationToken);
        _store.WriteError = new UnauthorizedAccessException("The file is read-only.");

        var upgraded = Create("1.3.0"); // must not throw: the app would not start

        Assert.Null(upgraded.PendingUpdate);
        Assert.Null(_settings.Settings.PendingUpdate);
    }

    [Fact]
    public async Task CheckIfDue_NotifiesOfAnUpdate_EvenIfThatCantBeSaved()
    {
        _store.WriteError = new IOException("The disk is full.");
        var checker = Create();

        await checker.CheckIfDueAsync(TestContext.Current.CancellationToken);

        Assert.Equal("v1.3.0", checker.PendingUpdate?.Version);
        _toasts.Verify(t => t.Show(UpdateChecker.ToastTag, "WanderLock", "Update is available.", It.IsAny<Action?>()), Times.Once());
    }

    // --- The pending update ---

    [Fact]
    public async Task PendingUpdate_OnceThatVersionIsInstalled_IsCleared()
    {
        await Create("1.2.0").CheckNowAsync(TestContext.Current.CancellationToken);

        var upgraded = Create("1.3.0");

        Assert.Null(upgraded.PendingUpdate);
        Assert.Null(_settings.Settings.PendingUpdate);
    }

    [Fact]
    public async Task PendingUpdate_HiddenWhileAutomaticChecksAreOff()
    {
        var checker = Create();
        await checker.CheckNowAsync(TestContext.Current.CancellationToken);

        _settings.Change(s => s.CheckForUpdatesAutomatically = false);

        Assert.Null(checker.PendingUpdate);
    }

    [Fact]
    public async Task PendingUpdate_SurvivesARestart()
    {
        Release("v1.3.0", ("WanderLock.msi", "https://github.com/owner/repo/setup.msi"));
        await Create().CheckNowAsync(TestContext.Current.CancellationToken);

        var reloaded = new SettingsService(_store, NoLog.Instance);
        var pending = new UpdateChecker(_source.Object, reloaded, "1.2.0", [".exe", ".msi"], () => _now, _toasts.Object, TestStrings.English, NoLog.Instance).PendingUpdate;

        Assert.Equal(new PendingUpdate("v1.3.0", "https://github.com/owner/repo/setup.msi", ReleaseUrl), pending);
    }
}
