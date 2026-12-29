using Microsoft.Win32;

namespace BLEUnlock.Windows.Test;

/// <summary>
/// <see cref="RegistryLaunchAtLogin"/> starts the app at sign-in through the current user's Run key.
/// </summary>
public class RegistryLaunchAtLoginTests
{
    [Fact]
    public void RegistryLaunchAtLogin_WritesAndRemovesTheRunValue()
    {
        var root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
        var keyPath = $@"{root}\Run";
        try
        {
            var log = new Mock<ILog>();
            var launch = new RegistryLaunchAtLogin(@"""C:\Apps\BLEUnlockWin.exe""", log.Object, keyPath, "BLEUnlockWin");
            Assert.False(launch.IsEnabled);

            launch.SetEnabled(true);
            Assert.True(launch.IsEnabled);
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Equal(@"""C:\Apps\BLEUnlockWin.exe""", key?.GetValue("BLEUnlockWin"));

            launch.SetEnabled(false);
            Assert.False(launch.IsEnabled);
            launch.SetEnabled(false); // removing twice is harmless
            Assert.Equal(["Start with Windows: turned on", "Start with Windows: turned off", "Start with Windows: turned off"],
                log.Invocations.Select(i => (string)i.Arguments[1]!));
        }
        finally
        {
            // Only this test's key: other registry tests run in parallel under the same parent.
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void AChangeThatFails_IsLogged_AndStillReported()
    {
        var log = new Mock<ILog>();
        var launch = new RegistryLaunchAtLogin("app", log.Object, new string('x', 300), "BLEUnlockWin"); // too long for a key

        Assert.ThrowsAny<Exception>(() => launch.SetEnabled(true));

        Assert.StartsWith("Start with Windows can't be changed: ", (string)Assert.Single(log.Invocations).Arguments[1]!);
    }

    [Fact]
    public void RegistryLaunchAtLogin_DefaultCommandIsTheRunningExecutable()
    {
        Assert.Equal($"\"{Environment.ProcessPath}\"", RegistryLaunchAtLogin.CurrentExecutableCommand());
    }
}