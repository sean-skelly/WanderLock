using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace WanderLock.Windows;

/// <summary>
/// Windows toasts that can be withdrawn, for an unpackaged app. Windows needs an app ID for that: it is
/// registered once under <c>HKCU\Software\Classes\AppUserModelId</c> (the app's name for the toast header),
/// and every toast carries a tag and group so <see cref="Remove"/> can find it, on screen or in Notification
/// Center. A click reaches the running app from both places, without a COM class or a shortcut (tried on Windows 11);
/// after the app has quit, nothing hears it. If toasts fail, the tray balloon is the fallback (it can't be withdrawn).
/// </summary>
/// <param name="log">Told when Windows refuses a toast.</param>
/// <param name="context">The app's thread, which handles clicks; null for the one Windows uses.</param>
/// <param name="fallback">Shows a title and text another way (the tray balloon) if toasts fail, and calls the action, if any,
/// when that is clicked.</param>
/// <param name="iconPath">Provides the icon file for the toast header, once; null for no icon.</param>
public sealed class WindowsToastNotifier(ILog log, SynchronizationContext? context, Action<string, string, Action?>? fallback = null,
    Func<string?>? iconPath = null) : IToastNotifier
{
    public const string AppId = "WanderLock";
    public const string AppIdKeyPath = @"Software\Classes\AppUserModelId\" + AppId;
    private const string Group = "WanderLock";

    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly SynchronizationContext? _context = context;
    private readonly Action<string, string, Action?>? _fallback = fallback;
    private readonly Func<string?>? _iconPath = iconPath;
    private readonly Dictionary<string, ToastNotification> _shown = []; // the last one of each tag, kept so that its click arrives
    private ToastNotifier? _notifier;

    /// <summary>Where the app writes its icon for the toast header: Windows needs an image file.</summary>
    public static string DefaultIconPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WanderLock", "WanderLock.png");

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
    public void Show(string tag, string title, string text, Action? clicked = null)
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
            var toast = new ToastNotification(xml) { Tag = tag, Group = Group };
            if (clicked is not null)
                toast.Activated += (_, _) => RunOnAppThread(clicked);
            _notifier.Show(toast);
            _shown[tag] = toast;
        }
        catch (Exception ex)
        {
            _log.Problem("Windows refused a notification, so the tray icon shows it", ex);
            _fallback?.Invoke(title, text, clicked);
        }
    }

    /// <summary>Do what a click asks for on the app's thread: Windows reports it on one of its own.</summary>
    public void RunOnAppThread(Action clicked)
    {
        ArgumentNullException.ThrowIfNull(clicked);
        if (_context is null)
            clicked();
        else
            _context.Post(_ => clicked(), null);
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
