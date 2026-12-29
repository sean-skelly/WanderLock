using Microsoft.Win32;

namespace BLEUnlock.Windows.Test;

/// <summary>
/// <see cref="RegistryLaunchAtLogin"/> starts the app at sign-in through the current user's Run key.
/// </summary>
public sealed class RegistryLaunchAtLoginTests : IDisposable
{
    // This test's own key: other registry tests run in parallel under the same parent.
    private readonly string _root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
    private readonly Mock<ILog> _log = new();
    private readonly RegistryLaunchAtLogin _launch;

    public RegistryLaunchAtLoginTests() =>
        _launch = new RegistryLaunchAtLogin(@"""C:\Apps\BLEUnlockWin.exe""", _log.Object, _root, "BLEUnlockWin");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);

    /// <summary>What Settings › Apps › Startup and Task Manager store: a state, and when it was turned off.</summary>
    private void WindowsStores(byte state)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{_root}\Explorer\StartupApproved\Run");
        key.SetValue("BLEUnlockWin", new byte[] { state, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, RegistryValueKind.Binary);
    }

    [Fact]
    public void RegistryLaunchAtLogin_WritesAndRemovesTheRunValue()
    {
        Assert.False(_launch.IsEnabled);

        _launch.SetEnabled(true);
        Assert.True(_launch.IsEnabled);
        using (var key = Registry.CurrentUser.OpenSubKey($@"{_root}\Run"))
            Assert.Equal(@"""C:\Apps\BLEUnlockWin.exe""", key?.GetValue("BLEUnlockWin"));

        _launch.SetEnabled(false);
        Assert.False(_launch.IsEnabled);
        _launch.SetEnabled(false); // removing twice is harmless
        Assert.Equal(["Start with Windows: turned on", "Start with Windows: turned off", "Start with Windows: turned off"],
            _log.Invocations.Select(i => (string)i.Arguments[1]!));
    }

    [Theory]
    [InlineData(0x02, true)]
    [InlineData(0x04, true)]
    [InlineData(0x06, true)]
    [InlineData(0x03, false)]
    [InlineData(0x07, false)]
    public void TurnedOffInWindowsSettings_IsNotEnabled(byte state, bool expected)
    {
        _launch.SetEnabled(true);

        WindowsStores(state);

        Assert.Equal(expected, _launch.IsEnabled);
    }

    [Fact]
    public void TurnedOffInWindowsSettings_TheMenuTurnsItOnAgain()
    {
        _launch.SetEnabled(true);
        WindowsStores(0x03);

        _launch.SetEnabled(true);

        Assert.True(_launch.IsEnabled);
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