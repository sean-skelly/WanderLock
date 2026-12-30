namespace WanderLock.Services;

/// <summary>
/// The log's lines about the run itself: its start, and its end by <see cref="Stopped"/> or
/// <see cref="SessionEnds"/>. A run that crashed or was ended by force can't log that, so the next one does.
/// </summary>
/// <param name="log">Where the lines go.</param>
/// <param name="before">What the log ended with before this run (<see cref="FileLog.NewestMessages"/>); empty if there
/// was no log.</param>
public sealed class RunLog(ILog log, IReadOnlyList<string> before)
{
    private const string StartedPrefix = "Started: ";
    private const string StillRunningPrefix = "Still running: ";
    private const string SessionEndsPrefix = "Windows ends the session: ";
    private const string StoppedLine = "Stopped";

    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly bool _lastRunWasCutOff = WasCutOff(before ?? throw new ArgumentNullException(nameof(before)));

    /// <summary>The first line of a file that a running app goes on in.</summary>
    /// <param name="version">What is running.</param>
    public static string StillRunning(string version) => StillRunningPrefix + version;

    /// <param name="version">What was started.</param>
    public void Started(string version)
    {
        _log.Info($"{StartedPrefix}{version}");
        if (_lastRunWasCutOff)
            _log.Info($"The last run didn't close normally: it crashed or was ended by force, or the PC went off");
    }

    /// <summary>Windows ends the session, and the app with it, perhaps before it can log that it stopped.</summary>
    public void SessionEnds(bool shuttingDown) =>
        _log.Info($"{SessionEndsPrefix}{(shuttingDown ? "shutting down or restarting" : "signing out")}");

    public void Stopped() => _log.Info($"{StoppedLine}");

    /// <summary>Whether the last run in these lines has no end.</summary>
    private static bool WasCutOff(IReadOnlyList<string> messages)
    {
        foreach (var message in messages.Reverse())
        {
            if (message == StoppedLine || message.StartsWith(SessionEndsPrefix, StringComparison.Ordinal))
                return false;
            if (message.StartsWith(StartedPrefix, StringComparison.Ordinal)
                || message.StartsWith(StillRunningPrefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
