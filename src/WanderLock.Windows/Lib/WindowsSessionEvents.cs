using Microsoft.Win32;

namespace WanderLock.Windows;

/// <summary>
/// Session locks and unlocks from <see cref="SystemEvents.SessionSwitch"/>, posted to the given context
/// (the UI thread in the app) like <see cref="WindowsPowerEvents"/>.
/// </summary>
public sealed class WindowsSessionEvents : ISessionEvents, IDisposable
{
    private readonly SynchronizationContext? _context;
    private readonly ILog _log;
    private readonly SingleListener<(Action Locked, Action Unlocked)> _listener = new();
    private bool _disposed;

    /// <param name="context">Where to report; null reports on the calling thread.</param>
    /// <param name="log">Told when another user or Remote Desktop takes the screen, or gives it back.</param>
    public WindowsSessionEvents(SynchronizationContext? context, ILog log)
    {
        _context = context;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public IDisposable Listen(Action locked, Action unlocked)
    {
        ArgumentNullException.ThrowIfNull(locked);
        ArgumentNullException.ThrowIfNull(unlocked);
        return _listener.Listen((locked, unlocked));
    }

    /// <summary>Report a session lock or unlock, and log the session going to another screen.</summary>
    public void HandleSessionSwitch(SessionSwitchReason reason)
    {
        var (locked, unlocked) = _listener.Current;
#pragma warning disable IDE0055 // aligned by hand
        var callback = reason switch
        {
            SessionSwitchReason.SessionLock   => locked,
            SessionSwitchReason.SessionUnlock => unlocked,
            _                                 => LogFor(reason),
        };
#pragma warning restore IDE0055
        if (callback is null)
            return;

        if (_context is null)
            callback();
        else
            _context.Post(_ => callback(), null);
    }

    /// <summary>What to log when the session goes to another screen: nobody at this PC may be using it then.</summary>
    private Action? LogFor(SessionSwitchReason reason) => reason switch
    {
        SessionSwitchReason.ConsoleDisconnect => () => _log.Info($"This session left the screen: someone switched user, or connected by Remote Desktop"),
        SessionSwitchReason.ConsoleConnect => () => _log.Info($"This session is on the screen"),
        SessionSwitchReason.RemoteConnect => () => _log.Info($"Remote Desktop connected to this session"),
        SessionSwitchReason.RemoteDisconnect => () => _log.Info($"Remote Desktop disconnected from this session"),
        _ => null,
    };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => HandleSessionSwitch(e.Reason);
}
