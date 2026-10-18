using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Service for showing application notifications
/// </summary>
public class NotificationService : INotificationService
{
    private readonly string _testFilePath;

    /// <summary>
    /// Singleton instance of the notification service
    /// </summary>
    public static readonly INotificationService Instance = new NotificationService(
        Path.Combine(Path.GetTempPath(), "bleunlock_notifications.json"));

    /// <summary>
    /// Get default notification settings
    /// </summary>
    public static NotificationSettings GetDefaultNotificationSettings()
    {
        return new NotificationSettings
        {
            ShowNotifications = true,
            AutoDismissSeconds = 5,
            MaxNotifications = 100,
            SoundEnabled = true
        };
    }

    public NotificationService(string filePath)
    {
        _testFilePath = filePath;
    }

    /// <summary>
    /// Show a notification with title and message
    /// </summary>
    public async Task ShowAsync(string title, string message, NotificationType type)
    {
        await Task.Delay(10); // Simulate notification delay
    }

    /// <summary>
    /// Remove a specific notification
    /// </summary>
    public void RemoveNotification(string id)
    {
        // Remove logic
    }

    public void Dispose()
    {
        // Cleanup logic
    }
}

/// <summary>
/// Notification settings for persistence
/// </summary>
public class NotificationSettings
{
    /// <summary>
    /// Whether notifications should be shown
    /// </summary>
    public bool ShowNotifications { get; set; } = true;

    /// <summary>
    /// Auto-dismiss duration in seconds
    /// </summary>
    public int AutoDismissSeconds { get; set; } = 5;

    /// <summary>
    /// Maximum number of notifications to keep
    /// </summary>
    public int MaxNotifications { get; set; } = 100;

    /// <summary>
    /// Whether sound should play on notification
    /// </summary>
    public bool SoundEnabled { get; set; } = true;
}
