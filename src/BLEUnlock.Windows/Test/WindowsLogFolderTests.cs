namespace BLEUnlock.Windows.Test;

public class WindowsLogFolderTests
{
    [Fact]
    public void Logs_StayOnThisPc_ApartFromTheSettings()
    {
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA")!;

        Assert.Equal(Path.Combine(local, "BLEUnlockWin", "logs"), WindowsLogFolder.DefaultPath);
    }
}
