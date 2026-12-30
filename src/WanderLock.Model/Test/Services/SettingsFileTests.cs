namespace WanderLock.Test.Services;

/// <summary><see cref="SettingsFile"/>: the settings as text in a file, here in a folder of each test's own.</summary>
public sealed class SettingsFileTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("WanderLockTests-");
    private string FilePath => Path.Combine(_dir.FullName, "settings.json");

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public void Constructor_RejectsNoPath() => Assert.Throws<ArgumentNullException>(() => new SettingsFile(null!));

    [Fact]
    public void WithoutAFile_NothingIsSaved() => Assert.Null(new SettingsFile(FilePath).Read());

    [Fact]
    public void WhatIsWritten_IsReadAgain_AndReplacesWhatWasThere()
    {
        new SettingsFile(FilePath).Write("""{ "AwayAfter": 30000, "LockWhenAway": false }""");
        Assert.Equal("""{ "AwayAfter": 30000, "LockWhenAway": false }""", new SettingsFile(FilePath).Read());

        new SettingsFile(FilePath).Write("{ }");
        Assert.Equal("{ }", new SettingsFile(FilePath).Read());
    }

    [Fact]
    public void TheFirstWrite_MakesTheFolder()
    {
        var path = Path.Combine(_dir.FullName, "WanderLock", "settings.json");

        new SettingsFile(path).Write("{ }");

        Assert.Equal("{ }", File.ReadAllText(path));
    }

    [Fact]
    public void AFileThatAnotherProgramHolds_CantBeRead()
    {
        File.WriteAllText(FilePath, "{ }");
        using var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Throws<IOException>(() => new SettingsFile(FilePath).Read());
    }

    [Fact]
    public void AFailedWrite_IsThrown()
    {
        Directory.CreateDirectory(FilePath); // a folder where the file should be

        var error = Record.Exception(() => new SettingsFile(FilePath).Write("{ }"));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name);
    }

    [Fact]
    public void TheSettingsService_KeepsTheSettingsInTheFile()
    {
        new SettingsService(new SettingsFile(FilePath), NoLog.Instance).Change(s => s.AwayRssiThreshold = -85);

        Assert.Equal(-85, new SettingsService(new SettingsFile(FilePath), NoLog.Instance).Settings.AwayRssiThreshold);
    }
}
