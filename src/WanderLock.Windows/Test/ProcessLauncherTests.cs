namespace WanderLock.Windows.Test;

/// <summary>Starting a program without waiting, with its exit code later.</summary>
public class ProcessLauncherTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task TheExitCode_ArrivesWhenTheProgramEnds(int exitCode)
    {
        var ended = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        new ProcessLauncher().Start(Cmd, ["/d", "/c", $"exit {exitCode}"], ended.SetResult);

        Assert.Equal(exitCode, await ended.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void WithoutInterestInTheEnd_ItJustStarts() => new ProcessLauncher().Start(Cmd, ["/d", "/c", "exit 0"]);

    [Fact]
    public void AMissingProgram_IsReportedAtOnce() =>
        Assert.Throws<System.ComponentModel.Win32Exception>(() => new ProcessLauncher().Start(Path.Combine(Environment.SystemDirectory, "no-such-program.exe"), [], _ => { }));
}