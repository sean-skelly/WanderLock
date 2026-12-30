using System.Diagnostics;

namespace WanderLock;

/// <summary>
/// Monotonic time for the proximity engine (unaffected by clock changes).
/// </summary>
public static class MonotonicClock
{
    public static TimeSpan Now() => Stopwatch.GetElapsedTime(0);
}
