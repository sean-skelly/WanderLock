namespace WanderLock.Services;

/// <summary>
/// Runs the steps of something that repeats. A step that throws is logged and the next ones still run: a problem with the
/// icon must not keep the computer from locking. <see cref="AutomationReactions"/> does the same for news.
/// </summary>
/// <param name="log">Told about a step that threw: once for each kind of error, not at every repeat.</param>
public sealed class StepRunner(ILog log)
{
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly HashSet<(string Name, Type Error)> _logged = [];

    /// <param name="name">What the step does, for the log: "Updating the icon".</param>
    public void Run(string name, Action step)
    {
        ArgumentNullException.ThrowIfNull(step);
        try
        {
            step();
        }
        catch (Exception ex)
        {
            if (_logged.Add((name, ex.GetType())))
                _log.UnexpectedError($"{name} failed (logged only once)", ex);
        }
    }
}
