namespace WanderLock.Windows.Test;

public class WindowsAppFilesTests
{
    [Fact]
    public void ByDefault_TheyAreInTheUsersAppDataFolder_TheLogsInTheLocalOne_AndThePasswordsWithThePlugIn()
    {
        // Existing users' files are here: these paths must not change.
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WanderLock");

        Assert.Equal(new WindowsAppFiles(Path.Combine(folder, "settings.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WanderLock", "data"),
            Path.Combine(folder, "event-actions.ps1"), WindowsLogFolder.DefaultPath), WindowsAppFiles.Default);
    }

    [Fact]
    public void WithAnotherSettingsFile_TheyAreAllBesideIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "elsewhere");

        Assert.Equal(new WindowsAppFiles(Path.Combine(folder, "mine.json"), Path.Combine(folder, "data"),
            Path.Combine(folder, "event-actions.ps1"), Path.Combine(folder, "logs")), WindowsAppFiles.Beside(Path.Combine(folder, "mine.json")));
    }
}
