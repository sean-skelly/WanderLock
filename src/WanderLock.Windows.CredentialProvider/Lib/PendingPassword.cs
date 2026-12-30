namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// The password for an accepted unlock request, from the app's request until LogonUI signs in with it. One at a time,
/// taken once, and wiped as soon as nobody needs it: when it is replaced, withdrawn, or not taken within
/// <see cref="Lifetime"/>.
/// </summary>
/// <remarks>
/// Safe to use from several threads: the pipe's, LogonUI's and the timer's. It has its own lock and calls nothing of the
/// provider's while holding it.
/// </remarks>
/// <param name="clock">The time, for a password whose timer is late.</param>
/// <param name="schedule">Runs an action once after a delay (a timer), until disposed; null if it can't.</param>
/// <param name="expired">Told, without the lock, when the timer wiped a password that nobody took.</param>
internal sealed class PendingPassword(Func<TimeSpan> clock, Func<TimeSpan, Action, IDisposable?> schedule, Action expired)
{
    /// <summary>How long an accepted request waits for LogonUI to take it.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private readonly Func<TimeSpan> _clock = clock;
    private readonly Func<TimeSpan, Action, IDisposable?> _schedule = schedule;
    private readonly Action _expired = expired;

    private char[]? _password; // null while nothing is waiting
    private int _request; // the number of the latest request
    private TimeSpan _heldAt;
    private IDisposable? _timer;

    /// <summary>
    /// Keep a copy of <paramref name="password"/>, instead of any held before, and wipe the caller's buffer.
    /// </summary>
    /// <returns>The request's number, for <see cref="Withdraw"/>.</returns>
    public int Hold(char[] password)
    {
        lock (_gate)
        {
            Wipe();
            _password = (char[])password.Clone();
            Array.Clear(password);
            _heldAt = _clock();
            var request = ++_request;
            _timer = _schedule(Lifetime, () => Expire(request));
            return request;
        }
    }

    /// <summary>Whether a password is waiting to be taken.</summary>
    public bool IsWaiting()
    {
        lock (_gate)
        {
            WipeIfTooOld();
            return _password is not null;
        }
    }

    /// <summary>Hand the password over, once: the caller wipes it. Null if there is none or it expired.</summary>
    public char[]? Take()
    {
        lock (_gate)
        {
            WipeIfTooOld();
            var password = _password;
            _password = null; // the caller's now: not wiped here
            StopTimer();
            return password;
        }
    }

    /// <summary>Wipe the password of this request, unless it was taken or a newer request replaced it.</summary>
    public void Withdraw(int request)
    {
        lock (_gate)
        {
            if (request == _request)
                Wipe();
        }
    }

    /// <summary>Wipe the password, if there is one.</summary>
    public void Clear()
    {
        lock (_gate)
            Wipe();
    }

    /// <summary>The timer for this request ran out: wipe its password now rather than whenever LogonUI next asks.</summary>
    private void Expire(int request)
    {
        lock (_gate)
        {
            if (request != _request || _password is null)
                return; // taken, replaced or cleared already
            Wipe();
        }
        _expired();
    }

    private void WipeIfTooOld()
    {
        if (_password is not null && _clock() - _heldAt > Lifetime)
            Wipe();
    }

    private void Wipe()
    {
        if (_password is not null)
            Array.Clear(_password);
        _password = null;
        StopTimer();
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
