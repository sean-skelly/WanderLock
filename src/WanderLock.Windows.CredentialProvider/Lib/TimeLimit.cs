namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// Asks Windows something that may take long, such as a lookup that waits on the network. LogonUI calls the plug-in on
/// the thread that draws the lock screen, so no answer may hold that thread up.
/// </summary>
internal static class TimeLimit
{
    /// <summary>The answer of <paramref name="ask"/>, if it comes within <paramref name="limit"/>.</summary>
    /// <remarks>A late one is dropped: its background thread is left to finish, or to end with the process.</remarks>
    /// <exception cref="TimeoutException">It took too long.</exception>
    public static T Ask<T>(Func<T> ask, TimeSpan limit)
    {
        // A thread of its own, so that lookups that hang can't use up the thread pool, which the pipe needs.
        var answer = Task.Factory.StartNew(ask, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return Task.WaitAny([answer], limit) == 0 ? answer.GetAwaiter().GetResult() : throw new TimeoutException();
    }
}
