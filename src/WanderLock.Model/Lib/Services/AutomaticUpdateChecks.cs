namespace WanderLock.Services;

/// <summary>
/// When automatic update checks run, as in the macOS app: at startup (<c>applicationDidFinishLaunching</c>) and
/// two seconds after each unlock (<c>onUnlock</c>). <see cref="UpdateChecker.CheckIfDueAsync"/> decides whether
/// GitHub is actually contacted. Only the running app hears a click on the notification, so it goes when the app quits.
/// </summary>
/// <param name="delay">Waits before the check after an unlock; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> by default.</param>
public sealed class AutomaticUpdateChecks(UpdateChecker checker, Func<TimeSpan, CancellationToken, Task>? delay = null) : IAutomationReaction, IDisposable
{
    public static readonly TimeSpan UnlockDelay = TimeSpan.FromSeconds(2);

    private readonly UpdateChecker _checker = checker ?? throw new ArgumentNullException(nameof(checker));
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly CancellationTokenSource _stop = new();
    private bool _started;
    private bool _disposed;

    /// <summary>The most recent automatic check, for tests and shutdown.</summary>
    public Task LastCheck { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Run the startup check; from then on, check after each unlock too. A notification that an earlier run left, because it
    /// didn't end with Quit, goes first.
    /// </summary>
    public Task StartAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _started = true;
        _checker.RemoveNotification();
        return LastCheck = RunAsync(TimeSpan.Zero);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stop.Cancel();
        _stop.Dispose();
        if (_started)
            _checker.RemoveNotification();
    }

    public void SessionUnlocked()
    {
        if (_started && !_disposed)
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
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
    }
}
