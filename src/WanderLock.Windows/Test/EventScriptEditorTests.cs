using System.Diagnostics;

namespace WanderLock.Windows.Test;

/// <summary>The menu's Edit Event Actions…: the file it creates, and what happens to one that is there already.</summary>
public sealed class EventScriptEditorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("WanderLock-").FullName;
    private readonly Mock<IProcessLauncher> _launcher = new();
    private readonly Mock<ILog> _log = new();

    private string ScriptPath => Path.Combine(_dir, "settings", "event-actions.ps1");

    private string EventList => Path.Combine(_dir, "settings", "events.txt");

    private EventScriptEditor Create() => new(ScriptPath, _launcher.Object, _log.Object);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void AMissingFile_IsCreatedWithTheExample_ThenOpenedInNotepad()
    {
        var fileWasThere = false;
        _launcher.Setup(l => l.Start(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), null)).Callback(() => fileWasThere = File.Exists(ScriptPath));

        var error = Create().Open();

        Assert.Equal("", error);
        Assert.True(fileWasThere);
        Assert.Equal(WindowsEventScript.NewFile, File.ReadAllText(ScriptPath));
        // The full path: a notepad.exe next to the app or in the current folder must never run instead.
        _launcher.Verify(l => l.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), new[] { ScriptPath }, null), Times.Once);
    }

    [Fact]
    public void ANewFile_KeepsOtherLettersThanEnglishOnes()
    {
        Create().Open();

        // Windows PowerShell only reads a file as UTF-8 if it starts with a byte order mark.
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(ScriptPath).Take(3));
    }

    [Theory]
    [InlineData("Write-Output 'mine'")]
    [InlineData("")]
    public void AFileThatIsThere_IsOpenedAsItIs(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ScriptPath)!);
        File.WriteAllText(ScriptPath, content);

        Assert.Equal("", Create().Open());

        Assert.Equal(content, File.ReadAllText(ScriptPath));
        _launcher.Verify(l => l.Start(It.IsAny<string>(), new[] { ScriptPath }, null), Times.Once);
    }

    [Fact]
    public void AFileThatCantBeCreated_IsReported_AndNothingOpens()
    {
        File.WriteAllText(Path.GetDirectoryName(ScriptPath)!, "a file where the folder should be");

        var error = Create().Open();

        Assert.NotEqual("", error);
        _log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(line => line.EndsWith(error))), Times.Once);
        _launcher.VerifyNoOtherCalls();
    }

    [Fact]
    public void AnEditorThatCantBeStarted_IsReported()
    {
        _launcher.Setup(l => l.Start(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), null))
            .Throws(new System.ComponentModel.Win32Exception("no Notepad"));

        Assert.Equal("no Notepad", Create().Open());
    }

    [Fact]
    public void ANewFile_DoesNothing_UntilTheExampleIsUncommented()
    {
        Create().Open();

        Assert.Equal((0, ""), Run("away"));
        Assert.False(File.Exists(EventList));
    }

    [Fact]
    public void TheExample_WritesDownEachEvent_OnceItIsUncommented()
    {
        Create().Open();
        // What its comment says: remove the lines with <# and #>.
        File.WriteAllLines(ScriptPath, File.ReadAllLines(ScriptPath).Where(line => line is not ("<#" or "#>")));

        Assert.All(EventScript.Events, name => Assert.Equal((0, ""), Run(name)));

        var lines = File.ReadAllLines(EventList);
        Assert.Equal(EventScript.Events.Count, lines.Length);
        Assert.Equal(4, lines.Count(line => line.EndsWith("MyPhone")));
    }

    [Fact]
    public void ANewFile_NamesEveryEvent()
    {
        var comments = WindowsEventScript.NewFile.Split(WindowsEventScript.Example)[0];

        Assert.All(EventScript.Events, name => Assert.Contains($"#   {name} ", comments));
        Assert.All(EventScript.Events, name => Assert.Contains($"'{name}' ", WindowsEventScript.Example));
    }

    /// <summary>Run the file as the app does.</summary>
    /// <returns>The exit code, and everything it wrote.</returns>
    private (int ExitCode, string Output) Run(string eventName)
    {
        var command = WindowsEventScript.CommandFor(ScriptPath);
        var start = new ProcessStartInfo(command.Program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] device = eventName == EventScript.UnlockedByHand ? [] : ["-55", "MyPhone", "00:11:22:33:44:55", "-55"];
        foreach (var argument in (string[])[.. command.Arguments, eventName, .. device])
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + errors.Result);
    }
}
