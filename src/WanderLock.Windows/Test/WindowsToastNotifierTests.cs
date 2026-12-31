using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// Windows toasts for an unpackaged app: the app ID is registered under HKCU so Windows can show the app's
/// name on its toasts, and each toast carries a tag so it can be removed again.
/// </summary>
public class WindowsToastNotifierTests
{
    [Fact]
    public void RegisterAppId_WritesTheDisplayName()
    {
        var root = $@"Software\WanderLock.Tests\{Guid.NewGuid():N}";
        var keyPath = $@"{root}\AppUserModelId\WanderLock";
        try
        {
            WindowsToastNotifier.RegisterAppId(keyPath, "WanderLock", iconPath: null);
            WindowsToastNotifier.RegisterAppId(keyPath, "WanderLock", iconPath: null); // again is harmless

            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            Assert.Equal("WanderLock", key?.GetValue("DisplayName"));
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
        var root = $@"Software\WanderLock.Tests\{Guid.NewGuid():N}";
        var keyPath = $@"{root}\AppUserModelId\WanderLock";
        try
        {
            WindowsToastNotifier.RegisterAppId(keyPath, "WanderLock", @"C:\Apps\icon.png");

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
        Assert.Equal(@"Software\Classes\AppUserModelId\WanderLock", WindowsToastNotifier.AppIdKeyPath);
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
    public void AClick_IsReportedOnTheAppsThread_WithTheTag()
    {
        // Windows reports it on a thread of its own, and the update dialog needs the UI thread.
        var uiThread = new RecordingContext();
        var notifier = new WindowsToastNotifier(NoLog.Instance, uiThread);
        var clicked = new List<string>();
        notifier.Clicked += clicked.Add;

        notifier.ReportClick("update");
        Assert.Empty(clicked);

        uiThread.RunAll();
        Assert.Equal(["update"], clicked);
    }

    [Fact]
    public void AClickThatNobodyWaitsFor_IsHarmless() =>
        new WindowsToastNotifier(NoLog.Instance, context: null).ReportClick("lock");

    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<Action> _posted = [];
        public override void Post(SendOrPostCallback d, object? state) => _posted.Add(() => d(state));
        public void RunAll() => _posted.ForEach(action => action());
    }

    [Fact]
    public void RemovingAToastThatIsntThere_IsHarmless()
    {
        // The lock toast is withdrawn on return even when it was never shown (or Windows dropped it).
        var notifier = new WindowsToastNotifier(NoLog.Instance, context: null);

        notifier.Remove($"no-such-toast-{Guid.NewGuid():N}");
    }
}
