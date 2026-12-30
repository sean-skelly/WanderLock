using Microsoft.Win32;

namespace WanderLock.Windows;

/// <summary>
/// Session locks and unlocks from <see cref="SystemEvents.SessionSwitch"/>, posted to the given context
/// (the UI thread in the app) like <see cref="WindowsPowerEvents"/>.
/// </summary>
public sealed class WindowsSessionEvents : ISessionEvents, IDisposable
{
    private readonly SynchronizationContext? _context;
    private readonly SingleListener<(Action Locked, Action Unlocked)> _listener = new();
    private bool _disposed;

    /// <param name="context">Where to report; null reports on the calling thread.</param>
    public WindowsSessionEvents(SynchronizationContext? context)
    {
        _context = context;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public IDisposable Listen(Action locked, Action unlocked)
    {
        ArgumentNullException.ThrowIfNull(locked);
        ArgumentNullException.ThrowIfNull(unlocked);
        return _listener.Listen((locked, unlocked));
    }

    /// <summary>Report a session lock or unlock.</summary>
    public void HandleSessionSwitch(SessionSwitchReason reason)
    {
        var (locked, unlocked) = _listener.Current;
#pragma warning disable IDE0055 // aligned by hand
        var callback = reason switch
        {
            SessionSwitchReason.SessionLock   => locked,
            SessionSwitchReason.SessionUnlock => unlocked,
            _                                 => null,
        };
#pragma warning restore IDE0055
        if (callback is null)
            return;

        if (_context is null)
            callback();
        else
            _context.Post(_ => callback(), null);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => HandleSessionSwitch(e.Reason);
}
