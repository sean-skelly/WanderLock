using BLEUnlockWin.Model.Proximity;
using System.IO;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// When automatic update checks run, as in the macOS app: at startup (<c>applicationDidFinishLaunching</c>) and
/// two seconds after each unlock (<c>onUnlock</c>). <see cref="UpdateChecker.CheckIfDueAsync"/> decides whether
/// GitHub is actually contacted.
/// </summary>
public sealed class AutomaticUpdateChecks : IDisposable
{
    public static readonly TimeSpan UnlockDelay = TimeSpan.FromSeconds(2);

    private readonly UpdateChecker _checker;
    private readonly ISessionEvents _session;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly CancellationTokenSource _stop = new();
    private bool _started;
    private bool _disposed;

    /// <param name="delay">Waits before the check after an unlock; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> by default.</param>
    public AutomaticUpdateChecks(UpdateChecker checker, ISessionEvents session, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _checker = checker ?? throw new ArgumentNullException(nameof(checker));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _delay = delay ?? Task.Delay;
    }

    /// <summary>The most recent automatic check, for tests and shutdown.</summary>
    public Task LastCheck { get; private set; } = Task.CompletedTask;

    /// <summary>Run the startup check and start listening for unlocks.</summary>
    public Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started)
        {
            _started = true;
            _session.Unlocked += OnUnlocked;
        }
        return LastCheck = RunAsync(TimeSpan.Zero);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_started)
            _session.Unlocked -= OnUnlocked;
        _stop.Cancel();
        _stop.Dispose();
    }

    private void OnUnlocked(object? sender, EventArgs e)
    {
        if (!_disposed)
            LastCheck = RunAsync(UnlockDelay);
    }

    // Automatic checks are silent: a failure only means no update is shown this time.
    private async Task RunAsync(TimeSpan delay)
    {
        try
        {
            var token = _stop.Token;
            if (delay > TimeSpan.Zero)
                await _delay(delay, token);
            await _checker.CheckIfDueAsync(token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or UnauthorizedAccessException)
        {
        }
    }
}
