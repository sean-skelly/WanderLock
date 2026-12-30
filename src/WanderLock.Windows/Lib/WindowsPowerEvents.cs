using Microsoft.Win32;

namespace WanderLock.Windows;

/// <summary>
/// System sleep and wake from <see cref="SystemEvents.PowerModeChanged"/>. SystemEvents raises on its own
/// thread, so sleep and wake are posted to the given context (the UI thread in the app) to keep the engine single-threaded.
/// </summary>
public sealed class WindowsPowerEvents : ISystemPowerEvents, IDisposable
{
    private readonly SynchronizationContext? _context;
    private readonly SingleListener<(Action Suspending, Action Resumed)> _listener = new();
    private bool _disposed;

    /// <param name="context">Where to report; null reports on the calling thread.</param>
    public WindowsPowerEvents(SynchronizationContext? context)
    {
        _context = context;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public IDisposable Listen(Action suspending, Action resumed)
    {
        ArgumentNullException.ThrowIfNull(suspending);
        ArgumentNullException.ThrowIfNull(resumed);
        return _listener.Listen((suspending, resumed));
    }

    /// <summary>Report sleep or wake for a power-mode change.</summary>
    public void HandlePowerModeChanged(PowerModes mode)
    {
        var (suspending, resumed) = _listener.Current;
#pragma warning disable IDE0055 // aligned by hand
        var callback = mode switch
        {
            PowerModes.Suspend => suspending,
            PowerModes.Resume  => resumed,
            _                  => null,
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
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => HandlePowerModeChanged(e.Mode);
}
