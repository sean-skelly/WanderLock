using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace BLEUnlock.Windows;

/// <summary>
/// Windows toasts that can be withdrawn, for an unpackaged app. Windows needs an app ID for that: it is
/// registered once under <c>HKCU\Software\Classes\AppUserModelId</c> (the app's name for the toast header),
/// and every toast carries a tag and group so <see cref="Remove"/> can find it, on screen or in Notification
/// Center. If toasts fail, the tray balloon is the fallback (it can't be withdrawn).
/// </summary>
/// <param name="log">Told when Windows refuses a toast.</param>
/// <param name="fallback">Shows a title and text another way (the tray balloon) if toasts fail.</param>
/// <param name="iconPath">Provides the icon file for the toast header, once; null for no icon.</param>
public sealed class WindowsToastNotifier(ILog log, Action<string, string>? fallback = null, Func<string?>? iconPath = null)
    : IToastNotifier
{
    public const string AppId = "BLEUnlockWin";
    public const string AppIdKeyPath = @"Software\Classes\AppUserModelId\" + AppId;
    private const string Group = "BLEUnlockWin";

    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly Action<string, string>? _fallback = fallback;
    private readonly Func<string?>? _iconPath = iconPath;
    private ToastNotifier? _notifier;

    /// <summary>Where the app writes its icon for the toast header: Windows needs an image file.</summary>
    public static string DefaultIconPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BLEUnlockWin", "BLEUnlockWin.png");

    /// <summary>Register the app ID with its display name (and icon, if any) under HKCU.</summary>
    public static void RegisterAppId(string keyPath, string displayName, string? iconPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue("DisplayName", displayName);
        if (iconPath is not null)
            key.SetValue("IconUri", iconPath);
    }

    [ExcludeFromCodeCoverage(Justification = "Only called by Show")]
    private string? IconPath()
    {
        try
        {
            return _iconPath?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Problem("The notification icon can't be written", ex);
            return null;
        }
    }

    /// <summary>A toast with a title line and a text line.</summary>
    public static string BuildToastXml(string title, string text) =>
        "<toast><visual><binding template=\"ToastGeneric\">" +
        $"<text>{Escape(title)}</text><text>{Escape(text)}</text>" +
        "</binding></visual></toast>";

    [ExcludeFromCodeCoverage(Justification = "Shows a real Windows toast; BuildToastXml and RegisterAppId are tested")]
    public void Show(string tag, string title, string text)
    {
        try
        {
            if (_notifier is null)
            {
                RegisterAppId(AppIdKeyPath, AppInfo.Name, IconPath());
                _notifier = ToastNotificationManager.CreateToastNotifier(AppId);
            }
            var xml = new XmlDocument();
            xml.LoadXml(BuildToastXml(title, text));
            _notifier.Show(new ToastNotification(xml) { Tag = tag, Group = Group });
        }
        catch (Exception ex)
        {
            _log.Problem("Windows refused a notification, so the tray icon shows it", ex);
            _fallback?.Invoke(title, text);
        }
    }

    public void Remove(string tag)
    {
        try
        {
            ToastNotificationManager.History.Remove(tag, Group, AppId);
        }
        catch (Exception ex)
        {
            _log.Problem("A notification can't be removed", ex);
        }
    }

    private static string Escape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
