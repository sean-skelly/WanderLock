namespace WanderLock.ViewModel;

/// <summary>
/// A check for updates that the user asks for, with Check for Updates… (macOS <c>checkForUpdates</c>) or by clicking the
/// notification about a new version: always asks GitHub, then shows the result. One at a time.
/// </summary>
/// <remarks>
/// A click asks again instead of showing what was found then: the notification may be days old, and that version may be
/// installed by now. Only the running app hears clicks, so the notification goes when the app quits.
/// </remarks>
public sealed class RequestedUpdateCheck(UpdateChecker updates, ITrayHost host, IToastNotifier toasts) : IDisposable
{
    private readonly UpdateChecker _updates = updates ?? throw new ArgumentNullException(nameof(updates));
    private readonly ITrayHost _host = host ?? throw new ArgumentNullException(nameof(host));
    private readonly IToastNotifier _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
    private bool _isRunning; // from the question to GitHub until the user closes the result
    private bool _started;

    /// <summary>
    /// Listen for clicks from now on. An earlier run that didn't end with Quit can have left its notification; it goes,
    /// because Windows can't pass a click on it to this run.
    /// </summary>
    public void Start()
    {
        _toasts.Remove(UpdateChecker.ToastTag);
        _toasts.Clicked += OnClicked;
        _started = true;
    }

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

    public void Dispose()
    {
        if (!_started)
            return;
        _started = false;
        _toasts.Clicked -= OnClicked;
        _toasts.Remove(UpdateChecker.ToastTag);
    }

    private void OnClicked(string tag)
    {
        if (tag == UpdateChecker.ToastTag)
            _ = RunAsync();
    }
}