namespace WanderLock.Windows.Test;

public class WindowsLogFolderTests
{
    [Fact]
    public void Logs_StayOnThisPc_ApartFromTheSettings()
    {
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA")!;

        Assert.Equal(Path.Combine(local, "WanderLock", "logs"), WindowsLogFolder.DefaultPath);
    }
}
