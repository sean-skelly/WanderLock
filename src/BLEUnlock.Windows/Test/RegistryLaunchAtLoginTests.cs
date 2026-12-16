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
            var launch = new RegistryLaunchAtLogin(@"""C:\Apps\BLEUnlockWin.exe""", keyPath, "BLEUnlockWin");
            Assert.False(launch.IsEnabled);

            launch.SetEnabled(true);
            Assert.True(launch.IsEnabled);
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Equal(@"""C:\Apps\BLEUnlockWin.exe""", key?.GetValue("BLEUnlockWin"));

            launch.SetEnabled(false);
            Assert.False(launch.IsEnabled);
            launch.SetEnabled(false); // removing twice is harmless
        }
        finally
        {
            // Only this test's key: other registry tests run in parallel under the same parent.
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void RegistryLaunchAtLogin_DefaultCommandIsTheRunningExecutable()
    {
        Assert.Equal($"\"{Environment.ProcessPath}\"", RegistryLaunchAtLogin.CurrentExecutableCommand());
    }
}