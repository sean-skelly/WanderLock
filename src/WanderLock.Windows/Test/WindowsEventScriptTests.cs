namespace WanderLock.Windows.Test;

public class WindowsEventScriptTests
{
    [Fact]
    public void TheScript_RunsInWindowsPowerShell_Hidden()
    {
        const string Script = @"C:\Scripts\event-actions.ps1";

        var command = WindowsEventScript.CommandFor(Script);

        Assert.Equal(Script, command.ScriptPath);
        // The full path: a powershell.exe next to the app or in the current folder must never run instead.
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), command.Program);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", Script],
            command.Arguments);
    }
}
