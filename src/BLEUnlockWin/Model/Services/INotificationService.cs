using System.Threading.Tasks;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Enum for notification types
/// </summary>
public enum NotificationType
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Interface for showing application notifications
/// </summary>
public interface INotificationService : IDisposable
{
    /// <summary>
    /// Show a notification with title and message
    /// </summary>
    Task ShowAsync(string title, string message, NotificationType type);

    /// <summary>
    /// Remove a specific notification
    /// </summary>
    void RemoveNotification(string id);
}
