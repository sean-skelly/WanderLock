using Microsoft.Win32;

namespace BLEUnlock.Windows.Test;

/// <summary>
/// Windows toasts for an unpackaged app: the app ID is registered under HKCU so Windows can show the app's
/// name on its toasts, and each toast carries a tag so it can be removed again.
/// </summary>
public class WindowsToastNotifierTests
{
    [Fact]
    public void RegisterAppId_WritesTheDisplayName()
    {
        var root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
        var keyPath = $@"{root}\AppUserModelId\BLEUnlockWin";
        try
        {
            WindowsToastNotifier.RegisterAppId(keyPath, "BLE Unlock Win", iconPath: null);
            WindowsToastNotifier.RegisterAppId(keyPath, "BLE Unlock Win", iconPath: null); // again is harmless

            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            Assert.Equal("BLE Unlock Win", key?.GetValue("DisplayName"));
            Assert.Null(key?.GetValue("IconUri"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void RegisterAppId_WritesTheIcon_WhenThereIsOne()
    {
        var root = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}";
        var keyPath = $@"{root}\AppUserModelId\BLEUnlockWin";
        try
        {
            WindowsToastNotifier.RegisterAppId(keyPath, "BLE Unlock Win", @"C:\Apps\icon.png");

            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            Assert.Equal(@"C:\Apps\icon.png", key?.GetValue("IconUri"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void AppIdKey_IsUnderTheCurrentUsersClasses()
    {
        Assert.Equal(@"Software\Classes\AppUserModelId\BLEUnlockWin", WindowsToastNotifier.AppIdKeyPath);
    }

    [Fact]
    public void ToastXml_HasTheTitleAndText_Escaped()
    {
        var xml = WindowsToastNotifier.BuildToastXml("Device is away", "Locked <by> \"BLE\" & co");

        Assert.Equal(
            "<toast><visual><binding template=\"ToastGeneric\">" +
            "<text>Device is away</text><text>Locked &lt;by&gt; \"BLE\" &amp; co</text>" +
            "</binding></visual></toast>",
            xml);
    }

    [Fact]
    public void RemovingAToastThatIsntThere_IsHarmless()
    {
        // The lock toast is withdrawn on return even when it was never shown (or Windows dropped it).
        var notifier = new WindowsToastNotifier(NoLog.Instance);

        notifier.Remove($"no-such-toast-{Guid.NewGuid():N}");
    }
}
