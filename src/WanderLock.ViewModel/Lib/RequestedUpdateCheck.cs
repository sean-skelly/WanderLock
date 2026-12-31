namespace WanderLock.ViewModel;

/// <summary>
/// A check for updates that the user asks for, with Check for Updates… (macOS <c>checkForUpdates</c>) or by clicking the
/// notification about a new version: always asks GitHub, then shows the result. One at a time.
/// </summary>
/// <remarks>
/// A click asks again instead of showing what was found then: the notification may be days old, and that version may be
/// installed by now.
/// </remarks>
public sealed class RequestedUpdateCheck(UpdateChecker updates, ITrayHost host)
{
    private readonly UpdateChecker _updates = updates ?? throw new ArgumentNullException(nameof(updates));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));
    private bool _isRunning; // from the question to GitHub until the user closes the result

    /// <summary>Check and show the result, unless that is going on already.</summary>
    public async Task RunAsync()
    {
        if (_isRunning)
            return;
        _isRunning = true;
        try
        {
            _host.ShowUpdateResult(await _updates.CheckNowAsync());
        }
        finally
        {
            _isRunning = false;
        }
    }
}