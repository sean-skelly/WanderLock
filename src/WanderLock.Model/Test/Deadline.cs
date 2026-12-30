using System.Runtime.ExceptionServices;

namespace WanderLock.Test;

/// <summary>
/// Runs code that might hang on a thread of its own and fails the test if it hasn't finished in time, so a
/// deadlock fails one test instead of stalling the whole run. A thread that does hang is a background thread:
/// it is left behind and doesn't keep the test process alive.
/// </summary>
internal static class Deadline
{
    public static void Run(TimeSpan limit, string what, Action action) =>
        Run<object?>(limit, what, () =>
        {
            action();
            return null;
        });

    public static T Run<T>(TimeSpan limit, string what, Func<T> action)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        })
        { IsBackground = true, Name = "Deadline: " + what };
        thread.Start();

        if (!thread.Join(limit))
            Assert.Fail($"{what} didn't finish within {limit.TotalSeconds:0.##} s: it hangs.");
        error?.Throw();
        return result;
    }
}
