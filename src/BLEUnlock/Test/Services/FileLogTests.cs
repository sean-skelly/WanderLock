namespace BLEUnlock.Test.Services;

/// <summary>
/// The log files: one a day, split when large, the old ones deleted, and never a reason for the app to fail.
/// </summary>
public sealed class FileLogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_root, "logs");
    private DateTime _now = new(2026, 12, 28, 17, 21, 2);
    private LogDetail _chosen = LogDetail.Normal;

    private string[] _introduction = [];

    private FileLog Create() => new(Folder, () => _now, () => _chosen, () => _introduction);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string[] Files() =>
        Directory.Exists(Folder) ? [.. Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)] : [];

    private string Read(string name) => File.ReadAllText(Path.Combine(Folder, name));

    private void Put(string name, int size = 1)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, name), new string('x', size));
    }

    [Fact]
    public void ALine_HasTheDateAndTime()
    {
        Create().Info($"Locked");

        Assert.Equal($"2026-12-28 17:21:02 Locked{Environment.NewLine}", Read("BLEUnlockWin-2026-12-28.log"));
    }

    [Theory]
    [InlineData(LogDetail.Off, "")]
    [InlineData(LogDetail.Normal, "normal")]
    [InlineData(LogDetail.Detailed, "normal,detailed")]
    public void OnlyTheChosenDetail_IsWritten(LogDetail chosen, string expected)
    {
        _chosen = chosen;
        var log = Create();

        log.Info($"normal");
        log.Detail($"detailed");

        var written = Files().SelectMany(f => File.ReadAllLines(Path.Combine(Folder, f))).Select(l => l.Split(' ')[^1]);
        Assert.Equal(expected, string.Join(",", written));
    }

    [Fact]
    public void TurnedOff_NoFolderIsMade()
    {
        _chosen = LogDetail.Off;

        Create().Info($"anything");

        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void AnotherChoice_CountsFromTheNextLine()
    {
        var log = Create();
        log.Detail($"before");
        _chosen = LogDetail.Detailed;

        log.Detail($"after");

        Assert.EndsWith("after", Assert.Single(File.ReadAllLines(Path.Combine(Folder, Files()[0]))));
    }

    [Fact]
    public void EachDay_HasItsOwnFile()
    {
        var log = Create();
        log.Info($"one");
        _now = _now.AddDays(1);
        log.Info($"two");

        Assert.Equal(["BLEUnlockWin-2026-12-28.log", "BLEUnlockWin-2026-12-29.log"], Files());
    }

    [Fact]
    public void EachFile_SaysWhatIsRunning_BeforeItsFirstLine() // people attach one file, not the one from the start
    {
        var log = Create();
        log.Info($"started"); // nothing to say yet
        _introduction = ["version 1", "settings"];
        log.Info($"one");

        _now = _now.AddDays(1);
        log.Info($"two");
        log.Info($"three");

        Assert.Equal(["started", "one"], Messages("BLEUnlockWin-2026-12-28.log"));
        Assert.Equal(["version 1", "settings", "two", "three"], Messages("BLEUnlockWin-2026-12-29.log"));
    }

    [Fact]
    public void TurnedOnLater_ItAlsoSaysWhatIsRunning()
    {
        _chosen = LogDetail.Off;
        var log = Create();
        log.Info($"started");
        _introduction = ["version 1"];

        _chosen = LogDetail.Normal;
        log.Info($"one");

        Assert.Equal(["version 1", "one"], Messages(Files()[0]));
    }

    [Fact]
    public void AnIntroductionThatFails_DoesNotDisturbTheLog()
    {
        var log = new FileLog(Folder, () => _now, () => _chosen, () => throw new InvalidOperationException());

        log.Info($"one");

        Assert.Equal(["one"], Messages(Files()[0]));
    }

    private string[] Messages(string name) => [.. File.ReadAllLines(Path.Combine(Folder, name)).Select(l => l["2026-12-28 17:21:02 ".Length..])];

    [Fact]
    public void AFullFile_IsFollowedByOneWithTheTimeInItsName()
    {
        Put("BLEUnlockWin-2026-12-28.log", (int)FileLog.MaximumFileSize);
        var log = Create();

        log.Info($"one");
        _now = _now.AddMinutes(1);
        log.Info($"two"); // still room in the new one

        Assert.Equal(["BLEUnlockWin-2026-12-28.log", "BLEUnlockWin-2026-12-28_172102.log"], Files());
        Assert.Contains("two", Read("BLEUnlockWin-2026-12-28_172102.log"));
    }

    [Fact]
    public void AfterARestart_TheNewestFileOfTheDayGoesOn()
    {
        Put("BLEUnlockWin-2026-12-28.log", (int)FileLog.MaximumFileSize);
        Put("BLEUnlockWin-2026-12-28_120000.log");

        Create().Info($"again");

        Assert.Contains("again", Read("BLEUnlockWin-2026-12-28_120000.log"));
        Assert.Equal(2, Files().Length);
    }

    [Fact]
    public void OldFiles_AreDeleted_AndOtherFilesAreLeftAlone()
    {
        Put("BLEUnlockWin-2026-11-26.log");
        Put("BLEUnlockWin-2026-11-26_080000.log");
        Put("BLEUnlockWin-2026-11-27.log"); // 31 days old: the last one kept
        Put("notes.log");
        Put("BLEUnlockWin-2026-12-01.log.txt");

        Create().Info($"today");

        Assert.Equal(["BLEUnlockWin-2026-11-27.log", "BLEUnlockWin-2026-12-01.log.txt", "BLEUnlockWin-2026-12-28.log", "notes.log"], Files());
    }

    [Fact]
    public void ItKeepsAMonth_AndAtMost100Megabytes()
    {
        Assert.Equal(31, FileLog.DaysKept);
        Assert.Equal(100L * 1024 * 1024, FileLog.MaximumFiles * FileLog.MaximumFileSize);
    }

    [Fact]
    public void ThereAreNeverTooManyFiles_TheOldestGoFirst()
    {
        for (var i = 0; i < FileLog.MaximumFiles + 5; i++)
            Put($"BLEUnlockWin-2026-12-27_10{i / 60:00}{i % 60:00}.log");

        Create().Info($"today");

        Assert.Equal(FileLog.MaximumFiles, Files().Length);
        Assert.Equal("BLEUnlockWin-2026-12-27_100006.log", Files()[0]);
        Assert.Equal("BLEUnlockWin-2026-12-28.log", Files()[^1]);
    }

    [Fact]
    public void SeveralLines_AreIndentedUnderTheirTime()
    {
        Create().Write(LogDetail.Normal, "first\r\nsecond\nthird");

        Assert.Equal(["2026-12-28 17:21:02 first", "    second", "    third"], File.ReadAllLines(Path.Combine(Folder, Files()[0])));
    }

    [Fact]
    public void AFolderThatCannotBeWritten_NeverFailsTheApp()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Folder, "a file where the folder should be");

        Create().Info($"lost");
    }

    [Fact]
    public void AFolderDeletedMeanwhile_IsMadeAgain()
    {
        var log = Create();
        log.Info($"one");
        Directory.Delete(Folder, recursive: true);

        log.Info($"two");

        Assert.Contains("two", Read("BLEUnlockWin-2026-12-28.log"));
    }

    [Fact]
    public void LinesFromSeveralThreads_AreAllWritten()
    {
        var log = Create();

        Parallel.For(0, 200, i => log.Info($"line {i}"));

        Assert.Equal(200, File.ReadAllLines(Path.Combine(Folder, Files()[0])).Length);
    }

    [Fact]
    public void TheNewestMessages_AreThoseOfTheNewestFile_WithoutTheirTimes()
    {
        Put("BLEUnlockWin-2026-12-27.log");
        var log = Create();
        log.Info($"one");
        log.Write(LogDetail.Normal, "two\nmore");

        Assert.Equal(["one", "two", "    more"], Create().NewestMessages());
    }

    [Fact]
    public void WithoutALog_ThereAreNoNewestMessages()
    {
        Assert.Empty(Create().NewestMessages());
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void ALogThatCannotBeRead_HasNoNewestMessages()
    {
        Create().Info($"one");
        using var open = new FileStream(Path.Combine(Folder, Files()[0]), FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Empty(Create().NewestMessages());
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        Assert.Throws<ArgumentNullException>(() => new FileLog(null!, () => _now, () => _chosen, () => []));
        Assert.Throws<ArgumentNullException>(() => new FileLog(Folder, null!, () => _chosen, () => []));
        Assert.Throws<ArgumentNullException>(() => new FileLog(Folder, () => _now, null!, () => []));
        Assert.Throws<ArgumentNullException>(() => new FileLog(Folder, () => _now, () => _chosen, null!));
    }
}
