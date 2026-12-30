namespace WanderLock.Services;

/// <summary>
/// The app's log, for finding out later why it did something. In the app: <see cref="FileLog"/> behind
/// <see cref="RedactingLog"/>; <see cref="NoLog"/> where nothing is to be kept.
/// </summary>
/// <remarks>
/// People attach logs to public issues, so never write a password, key, device name or address: a device is
/// "device 1" (<see cref="DeviceNumbers"/>). The text is English in every language. May be called from any thread, and
/// never throws.
/// </remarks>
public interface ILog
{
    /// <param name="detail">The least <see cref="Settings.LogDetail"/> the line is for: Normal or Detailed.</param>
    void Write(LogDetail detail, string message);
}

/// <summary>
/// The kinds of line. They take interpolated strings, so numbers are written the same way in every language.
/// </summary>
public static class LogLines
{
    /// <summary>Something happened that helps to explain what the app did.</summary>
    public static void Info(this ILog log, FormattableString message) =>
        log.Write(LogDetail.Normal, FormattableString.Invariant(message));

    /// <summary>Frequent or minor news, only for tracking a problem down.</summary>
    public static void Detail(this ILog log, FormattableString message) =>
        log.Write(LogDetail.Detailed, FormattableString.Invariant(message));

    /// <summary>Something failed that the app can do without.</summary>
    /// <param name="what">What failed, "Saving failed".</param>
    public static void Problem(this ILog log, string what, Exception problem) =>
        log.Write(LogDetail.Normal, $"{what}: {problem.GetType().Name}: {problem.Message}");

    /// <summary>An error nobody expected: with where it happened.</summary>
    public static void UnexpectedError(this ILog log, string what, Exception error) =>
        log.Write(LogDetail.Normal, $"{what}: {error}");
}

/// <summary>Keeps nothing: for the simulated devices, tests and tools.</summary>
public sealed class NoLog : ILog
{
    private NoLog()
    {
    }

    public static ILog Instance { get; } = new NoLog();

    public void Write(LogDetail detail, string message)
    {
    }
}
