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
        new SettingsFile(FilePath).Write(/*lang=json,strict*/ """{ "AwayAfter": 30000, "LockWhenAway": false }""");
        Assert.Equal(/*lang=json,strict*/ """{ "AwayAfter": 30000, "LockWhenAway": false }""", new SettingsFile(FilePath).Read());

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
    public void AFileThatAnotherProgramHoldsForAMoment_IsReadOnceItIsFree()
    {
        File.WriteAllText(FilePath, "{ }");
        using var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = 0;
        var file = new SettingsFile(FilePath, wait: _ =>
        {
            if (++waits == 2)
                held.Dispose();
        });

        Assert.Equal("{ }", file.Read());
        Assert.Equal(2, waits);
    }

    [Fact]
    public void AFileThatAnotherProgramKeeps_CantBeRead_AndTheStartIsHeldUpForLessThanASecond()
    {
        File.WriteAllText(FilePath, "{ }");
        using var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        var waited = TimeSpan.Zero;

        Assert.Throws<IOException>(() => new SettingsFile(FilePath, wait: time => waited += time).Read());

        Assert.Equal(TimeSpan.FromMilliseconds(800), waited);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("damaged")]
    public void AFileThatIsFree_OrMissing_IsReadWithoutWaiting(string? content)
    {
        if (content is not null)
            File.WriteAllText(FilePath, content);

        Assert.Equal(content, new SettingsFile(FilePath, wait: _ => Assert.Fail("It waited.")).Read());
    }

    [Fact]
    public void AFailedWrite_IsThrown()
    {
        Directory.CreateDirectory(FilePath); // a folder where the file should be

        var error = Record.Exception(() => new SettingsFile(FilePath).Write("{ }"));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name);
    }

    // ----- A save that is interrupted: the old settings stay -----

    [Fact]
    public void AWrite_NeverChangesTheOldFileItself()
    {
        // Whoever has the old file open still sees all of it, so a crash at any moment leaves the old or the new settings.
        File.WriteAllText(FilePath, "the old settings");
        using var old = new StreamReader(new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

        new SettingsFile(FilePath).Write("the new settings");

        Assert.Equal("the old settings", old.ReadToEnd());
        Assert.Equal("the new settings", File.ReadAllText(FilePath));
    }

    [Fact]
    public void AWriteThatFailsMidway_LeavesTheOldSettings_AndTheNextOneWorks()
    {
        File.WriteAllText(FilePath, "the old settings");
        var file = new SettingsFile(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read)) // it can't be replaced
        {
            var error = Record.Exception(() => file.Write("the new settings"));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name);
        }
        Assert.Equal("the old settings", file.Read());

        file.Write("the new settings");

        Assert.Equal("the new settings", file.Read());
        Assert.Single(_dir.GetFiles()); // nothing is left behind
    }

    [Fact]
    public void WhatACrashLeftHalfWritten_IsNotRead_AndGoesWithTheNextWrite()
    {
        File.WriteAllText(FilePath, "the old settings");
        File.WriteAllText(FilePath + ".new", "the new sett and much more than the next write");
        var file = new SettingsFile(FilePath);
        Assert.Equal("the old settings", file.Read());

        file.Write("the new settings");

        Assert.Equal("the new settings", file.Read());
        Assert.Single(_dir.GetFiles());
    }

    // ----- Backing up -----

    [Fact]
    public void ABackup_IsBesideTheFile_AndReplacesAnEarlierOne()
    {
        var file = new SettingsFile(FilePath);
        var backup = Path.Combine(_dir.FullName, "settings.unreadable.json");

        foreach (var content in new[] { "damaged", "damaged again" })
        {
            File.WriteAllText(FilePath, content);
            file.MakeBackup(SettingsBackup.Unreadable);
            Assert.Equal(content, File.ReadAllText(backup));
            Assert.Equal(content, file.Read()); // still there
        }
    }

    [Fact]
    public void TheSettingsOfAnEarlierVersion_AreBackedUpUnderAnotherName()
    {
        File.WriteAllText(FilePath, "damaged");
        var file = new SettingsFile(FilePath);
        file.MakeBackup(SettingsBackup.Unreadable);

        File.WriteAllText(FilePath, "from an earlier version");
        file.MakeBackup(SettingsBackup.EarlierVersion);

        Assert.Equal("from an earlier version", File.ReadAllText(Path.Combine(_dir.FullName, "settings.previous.json")));
        Assert.Equal("damaged", File.ReadAllText(Path.Combine(_dir.FullName, "settings.unreadable.json")));
    }

    [Fact]
    public void WithoutAFile_ThereIsNothingToBackUp()
    {
        new SettingsFile(FilePath).MakeBackup(SettingsBackup.Unreadable);

        Assert.Empty(_dir.GetFiles());
    }

    [Fact]
    public void AFileThatAnotherProgramHolds_CantBeBackedUp()
    {
        File.WriteAllText(FilePath, "{ }");
        using var held = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Throws<IOException>(() => new SettingsFile(FilePath).MakeBackup(SettingsBackup.Unreadable));
    }

    [Fact]
    public void ADamagedFile_IsBackedUp_WhenTheSettingsServiceSaves()
    {
        File.WriteAllText(FilePath, "\0\0\0\0");

        new SettingsService(new SettingsFile(FilePath), NoLog.Instance).Change(s => s.AwayRssiThreshold = -85);

        Assert.Equal("\0\0\0\0", File.ReadAllText(Path.Combine(_dir.FullName, "settings.unreadable.json")));
        Assert.Equal(-85, new SettingsService(new SettingsFile(FilePath), NoLog.Instance).Settings.AwayRssiThreshold);
    }

    [Fact]
    public void TheSettingsService_KeepsTheSettingsInTheFile()
    {
        new SettingsService(new SettingsFile(FilePath), NoLog.Instance).Change(s => s.AwayRssiThreshold = -85);

        Assert.Equal(-85, new SettingsService(new SettingsFile(FilePath), NoLog.Instance).Settings.AwayRssiThreshold);
    }
}
