namespace WanderLock.Wpf.Test;

/// <summary>What the user guide says, compared with what the app does.</summary>
public class UserGuideTests
{
    [Fact]
    public void TheScriptInTheGuide_IsTheExampleInANewFile()
    {
        var guide = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "docs", "USER_GUIDE.md"));

        Assert.Contains($"```powershell\n{Lines(WindowsEventScript.Example)}\n```", Lines(guide));
        Assert.Contains(Lines(WindowsEventScript.Example), Lines(WindowsEventScript.NewFile));
    }

    private static string Lines(string text) => text.ReplaceLineEndings("\n");
}
