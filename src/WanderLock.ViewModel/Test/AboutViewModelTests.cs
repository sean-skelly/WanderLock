namespace WanderLock.ViewModel.Test;

/// <summary>
/// The About window (macOS AboutBox): name, version, credits for the macOS originals with links, the MIT
/// licence notice, and Visit Homepage / Release Notes.
/// </summary>
public class AboutViewModelTests
{
    private readonly Mock<IUrlOpener> _opener = new();
    private readonly Mock<ILogFolder> _logs = new();

    private AboutViewModel Create(IStrings? strings = null) =>
        new(strings ?? TestStrings.English, _opener.Object, _logs.Object, "1.2.3", "Notices of others");

    [Fact]
    public void ShowsTheNameAndVersion()
    {
        var about = Create();

        Assert.Equal("About WanderLock", about.Title);
        Assert.Equal("WanderLock", about.Name);
        Assert.Equal("WanderLock version 1.2.3", about.VersionText);
    }

    [Fact]
    public void CreditsTheMacOriginals()
    {
        var about = Create();

        Assert.Equal("BLEUnlock by Takeshi Sone", about.OriginalText);
        Assert.Equal("macOS fork by Skyearn", about.ForkText);
    }

    [Fact]
    public void Links_OpenTheirPages()
    {
        var about = Create();

        about.OpenOriginalCommand.Execute(null);
        about.OpenForkCommand.Execute(null);
        about.OpenHomepageCommand.Execute(null);
        about.OpenReleaseNotesCommand.Execute(null);

        _opener.Verify(o => o.Open("https://github.com/ts1/BLEUnlock"));
        _opener.Verify(o => o.Open("https://github.com/Skyearn/BLEUnlock"));
        _opener.Verify(o => o.Open("https://github.com/sean-skelly/WanderLock"));
        _opener.Verify(o => o.Open("https://github.com/sean-skelly/WanderLock/releases"));
        _opener.VerifyNoOtherCalls();
    }

    [Fact]
    public void OpenLogs_OpensTheirFolder()
    {
        var about = Create();

        about.OpenLogsCommand.Execute(null);

        Assert.Equal("Open Logs", about.LogsText);
        _logs.Verify(l => l.Open(), Times.Once);
        _opener.VerifyNoOtherCalls();
    }

    [Fact]
    public void License_IsTheRepositorysLicenseFile()
    {
        var file = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "LICENSE"));

        Assert.Equal(Normalize(file), Normalize(Create().LicenseText));
    }

    [Fact]
    public void License_HasTheWholeMitText()
    {
        // .NET's license in the third-party notices is the same MIT text.
        var notices = OneLine(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "THIRD-PARTY-NOTICES.txt")));
        var license = OneLine(Create().LicenseText);

        Assert.Contains(license[license.IndexOf("Permission is hereby granted", StringComparison.Ordinal)..], notices);

        static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void ThirdPartyNotices_AreTheFrontEnds()
    {
        var about = Create();

        Assert.Equal("Third-Party Notices", about.NoticesHeading);
        Assert.Equal("Notices of others", about.NoticesText);
    }

    [Fact]
    public void ButtonsAndHeadings_AreText()
    {
        var about = Create();

        Assert.Equal("Visit Homepage", about.HomepageText);
        Assert.Equal("Release Notes", about.ReleaseNotesText);
        Assert.Equal("License", about.LicenseHeading);
        Assert.Equal("OK", about.CloseText);
    }

    [Fact]
    public void UsesTheLanguageItIsGiven()
    {
        var about = Create(new ResourceStrings(System.Globalization.CultureInfo.GetCultureInfo("de-DE")));

        Assert.Equal("Über WanderLock", about.Title);
        Assert.Equal("Versionshinweise", about.ReleaseNotesText);
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new AboutViewModel(null!, _opener.Object, _logs.Object, "1.0.0", ""));
        Assert.Throws<ArgumentNullException>(() => new AboutViewModel(TestStrings.English, null!, _logs.Object, "1.0.0", ""));
        Assert.Throws<ArgumentNullException>(() => new AboutViewModel(TestStrings.English, _opener.Object, null!, "1.0.0", ""));
        Assert.Throws<ArgumentNullException>(() => new AboutViewModel(TestStrings.English, _opener.Object, _logs.Object, null!, ""));
        Assert.Throws<ArgumentNullException>(() => new AboutViewModel(TestStrings.English, _opener.Object, _logs.Object, "1.0.0", null!));
    }

    private static string Normalize(string text) => text.TrimStart('﻿').ReplaceLineEndings("\n").Trim();
}
