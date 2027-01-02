namespace WanderLock.Test.Services;

/// <summary>The log's first and last lines of a run, and what they say about how the run before ended.</summary>
public class RunLogTests
{
    private const string Abrupt = "The last run didn't close normally: it crashed or was ended by force, or the PC went off";

    private readonly List<string> _lines = [];
    private readonly ILog _log;

    public RunLogTests()
    {
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(LogDetail.Normal, It.IsAny<string>())).Callback((LogDetail _, string line) => _lines.Add(line));
        _log = log.Object;
    }

    private List<string> StartAfter(params string[] before)
    {
        new RunLog(_log, before).Started("version 1");
        return _lines;
    }

    [Fact]
    public void AFirstStart_SaysNothingAboutARunBefore()
    {
        Assert.Equal(["Started: version 1"], StartAfter());
    }

    [Fact]
    public void AfterANormalEnd_OnlyTheStartIsLogged()
    {
        var before = new RunLog(_log, []);
        before.Started("version 1");
        before.Stopped();

        Assert.Equal(["Started: version 1"], StartAfter([.. _lines])[2..]);
    }

    [Theory]
    [InlineData(true, "Windows ends the session: shutting down or restarting")]
    [InlineData(false, "Windows ends the session: signing out")]
    public void AfterWindowsEndedTheSession_OnlyTheStartIsLogged(bool shuttingDown, string line)
    {
        // Windows may end the app before it can write "Stopped", with a last line from something else.
        var before = new RunLog(_log, []);
        before.Started("version 1");
        before.SessionEnds(shuttingDown);
        Assert.Equal(line, _lines[^1]);

        Assert.Equal(["Started: version 1"], StartAfter([.. _lines, "Windows reports the display off"])[2..]);
    }

    [Fact]
    public void AfterARunWithoutAnEnd_ThatIsLogged()
    {
        Assert.Equal(["Started: version 1", Abrupt], StartAfter("Started: version 1", "Settings: x", "Signal: device 1"));
    }

    [Fact]
    public void OnlyTheLastRunCounts()
    {
        Assert.Equal(["Started: version 1", Abrupt], StartAfter("Started: version 1", "Stopped", "Started: version 1"));
    }

    [Fact]
    public void ARunThatWentOnInANewFile_CountsToo()
    {
        Assert.Equal(["Started: version 1", Abrupt], StartAfter(RunLog.StillRunning("version 1"), "Settings: x"));
        Assert.Equal("Still running: version 1", RunLog.StillRunning("version 1"));
    }

    [Fact]
    public void TheEventScript_IsNotMistakenForAStart()
    {
        Assert.Equal(["Started: version 1"], StartAfter("Started: version 1", "Stopped", "Started the event script: away"));
    }

    [Theory]
    [InlineData(200, true, "The system's last full start was 3 h 20 min ago; the PC is locked")]
    [InlineData(4, false, "The system's last full start was 0 h 4 min ago; the PC isn't locked")]
    [InlineData(6005, null, "The system's last full start was 100 h 5 min ago")]
    public void TheComputer_IsDescribed(int minutes, bool? isLocked, string expected)
    {
        new RunLog(_log, []).Computer(TimeSpan.FromMinutes(minutes), isLocked);

        Assert.Equal([expected], _lines);
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        Assert.Throws<ArgumentNullException>(() => new RunLog(null!, []));
        Assert.Throws<ArgumentNullException>(() => new RunLog(_log, null!));
    }
}
