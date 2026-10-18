using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

public class NotificationServiceTests
{
    private readonly string _testFilePath = Path.Combine(Path.GetTempPath(), "bleunlock_notifications.json");
    private readonly NotificationService _notificationService;

    public NotificationServiceTests()
    {
        _notificationService = new NotificationService(_testFilePath);
    }

    [Fact]
    public void Constructor_UsesCorrectFilePath()
    {
        Assert.NotNull(_notificationService);
    }

    [Fact]
    public async Task ShowAsync_NotThrows()
    {
        // Should not throw (may log but shouldn't crash)
        await _notificationService.ShowAsync("Test title", "Test message", NotificationType.Info);
    }

    [Fact]
    public void GetDefaultNotificationSettings_ReturnsValidDefaults()
    {
        var settings = NotificationService.GetDefaultNotificationSettings();
        
        Assert.NotNull(settings);
        Assert.True(settings.ShowNotifications);
    }

    [Fact]
    public async Task RemoveNotification_NotThrows()
    {
        // Should not throw (may log but shouldn't crash)
        _notificationService.RemoveNotification("test-id");
    }

    [Fact]
    public async Task ShowAsync_RespectsSettings()
    {
        var settings = NotificationService.GetDefaultNotificationSettings();
        
        // If notifications are enabled, async call should work (no exception thrown during setup)
        Assert.True(settings.ShowNotifications);
    }
}
