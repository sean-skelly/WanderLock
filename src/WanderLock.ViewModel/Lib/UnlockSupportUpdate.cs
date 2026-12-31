namespace WanderLock.ViewModel;

/// <summary>
/// Update Unlock Support…, and the notification about it: this app carries a newer sign-in plug-in than the installed one.
/// The menu entry alone is easy to miss, and the plug-in can have a security fix.
/// </summary>
/// <remarks>
/// Only a new copy of the app brings a new plug-in, so looking once at the start is enough. The notification is shown once
/// for each version of the plug-in; the menu entry stays until it is installed.
/// </remarks>
public sealed class UnlockSupportUpdate(IUnlockSupport support, ISettingsService settings, ITrayHost host, IToastNotifier toasts, IStrings strings) : IDisposable
{
    public const string ToastTag = "unlock-support";

    private readonly IUnlockSupport _support = support ?? throw new ArgumentNullException(nameof(support));
    private readonly ISettingsService _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));
    private readonly IToastNotifier _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
    private readonly IStrings _strings = strings ?? throw new ArgumentNullException(nameof(strings));
    private bool _started;

    /// <summary>Whether there is something to update, needed or not.</summary>
    public bool IsOffered => _support.HasUpdate || _support.RequiresUpdate;

    /// <summary>
    /// Show the notification, unless this version had one. One that an earlier run left goes first: Windows can't pass a
    /// click on it to this run.
    /// </summary>
    public void Start()
    {
        _toasts.Remove(ToastTag);
        _started = true;

        var version = _support.CarriedVersion.ToString();
        if (!IsOffered || _settings.Settings.AnnouncedUnlockSupport == version)
            return;
        _toasts.Show(ToastTag, AppInfo.Name,
            _strings[_support.RequiresUpdate ? Text.NotificationUnlockSupportRequired : Text.NotificationUnlockSupportUpdate], OnClicked);
        _settings.Change(s => s.AnnouncedUnlockSupport = version); // if it can't be saved, the next start says it again
    }

    /// <summary>Install this copy's plug-in over the installed one (asks for administrator rights).</summary>
    public void Run()
    {
        _toasts.Remove(ToastTag);
        _host.InstallUnlockSupport();
    }

    public void Dispose()
    {
        if (!_started)
            return;
        _started = false;
        _toasts.Remove(ToastTag);
    }

    // A click can come late: by then unlock support may be up to date, or removed.
    private void OnClicked()
    {
        if (IsOffered)
            Run();
    }
}
