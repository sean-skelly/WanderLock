namespace WanderLock;

/// <summary>
/// The callbacks of the one listener a source reports to, for sources that by design have exactly one (the
/// rest of the app uses events where several parts listen). A second listener is refused, so the design is
/// checked; disposing the handle <see cref="Listen"/> returns stops the callbacks.
/// </summary>
/// <remarks>
/// Lock-free: a source may read <see cref="Current"/> on another thread (or for every advertisement) while the
/// listener starts or stops.
/// </remarks>
/// <typeparam name="T">A callback, or a tuple of callbacks, such as <c>(Action Suspending, Action Resumed)</c>.</typeparam>
public sealed class SingleListener<T>
{
    private Registration? _registration;

    /// <summary>The listener's callbacks; default (null callbacks) while nobody listens.</summary>
    public T? Current => Volatile.Read(ref _registration) is { } registration ? registration.Callbacks : default;

    /// <summary>Report to <paramref name="callbacks"/> until the returned handle is disposed.</summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    public IDisposable Listen(T callbacks)
    {
        ArgumentNullException.ThrowIfNull(callbacks);
        var registration = new Registration(this, callbacks);
        if (Interlocked.CompareExchange(ref _registration, registration, null) is not null)
            throw new InvalidOperationException("This source reports to one listener, and it already has one.");
        return registration;
    }

    private sealed class Registration(SingleListener<T> owner, T callbacks) : IDisposable
    {
        public T Callbacks { get; } = callbacks;

        // Only clears its own registration: an old handle disposed again can't stop the next listener.
        public void Dispose() => Interlocked.CompareExchange(ref owner._registration, null, this);
    }
}
