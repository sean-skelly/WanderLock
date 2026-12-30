using System.Reflection;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// The password between the app's request and LogonUI's sign-in: used once, and wiped as soon as nobody needs it.
/// </summary>
public sealed class PendingPasswordTests
{
    private TimeSpan _now = TimeSpan.FromSeconds(100);
    private readonly List<(TimeSpan Delay, Action Fire, Mock<IDisposable> Timer)> _timers = [];
    private int _expired;
    private readonly PendingPassword _pending;

    public PendingPasswordTests()
    {
        _pending = new PendingPassword(() => _now, Schedule, () => _expired++);
    }

    private IDisposable Schedule(TimeSpan delay, Action fire)
    {
        var timer = new Mock<IDisposable>();
        _timers.Add((delay, fire, timer));
        return timer.Object;
    }

    private int Hold(string password) => _pending.Hold(password.ToCharArray());

    private string Take() => new(_pending.Take());

    [Fact]
    public void NothingHeld_NothingToTake()
    {
        Assert.False(_pending.IsWaiting());
        Assert.Null(_pending.Take());
    }

    [Fact]
    public void AHeldPassword_IsTakenOnce()
    {
        Hold("pw");
        Assert.True(_pending.IsWaiting());
        Assert.True(_pending.IsWaiting()); // asking doesn't use it up

        Assert.Equal("pw", Take());

        Assert.False(_pending.IsWaiting());
        Assert.Null(_pending.Take());
    }

    [Fact]
    public void Hold_WipesTheCallersBuffer_AndKeepsItsOwnCopy()
    {
        var buffer = "pw".ToCharArray();

        _pending.Hold(buffer);

        Assert.Equal(new char[2], buffer);
        Assert.Equal("pw", Take());
    }

    [Fact]
    public void AfterItsLifetime_ItIsGone_EvenIfTheTimerIsLate()
    {
        Hold("pw");

        _now += PendingPassword.Lifetime;
        Assert.True(_pending.IsWaiting());
        _now += TimeSpan.FromMilliseconds(1);

        Assert.Null(_pending.Take());
        Assert.False(_pending.IsWaiting());
        _now -= PendingPassword.Lifetime;
        Assert.False(_pending.IsWaiting()); // wiped, not only hidden
    }

    [Fact]
    public void TheTimer_WipesItAfterItsLifetime_AndSaysSo()
    {
        Hold("pw");
        var (delay, fire, _) = Assert.Single(_timers);
        Assert.Equal(PendingPassword.Lifetime, delay);

        fire();

        Assert.Null(_pending.Take());
        Assert.Equal(1, _expired);
    }

    [Fact]
    public void TheExpiry_IsReportedWithoutHoldingTheLock()
    {
        // The provider tells LogonUI, which may ask for the credential on another thread before that call returns.
        PendingPassword? pending = null;
        var reported = false;
        pending = new PendingPassword(() => _now, Schedule, () =>
        {
            Deadline.Run(TimeSpan.FromSeconds(10), "another thread's question during the report", () => pending!.IsWaiting());
            reported = true;
        });
        pending.Hold("pw".ToCharArray());

        _timers[0].Fire();

        Assert.True(reported);
    }

    [Fact]
    public void ANewerPassword_ReplacesTheOld_AndTheOldTimerLeavesItAlone()
    {
        Hold("first");
        Hold("second");
        _timers[0].Timer.Verify(t => t.Dispose(), Times.Once);

        _timers[0].Fire(); // a timer already running may still fire

        Assert.Equal(0, _expired);
        Assert.Equal("second", Take());
    }

    [Fact]
    public void Taking_StopsTheTimer_AndOneThatFiresAnywayReportsNothing()
    {
        Hold("pw");
        _pending.Take();
        _timers[0].Timer.Verify(t => t.Dispose(), Times.Once);

        _timers[0].Fire();

        Assert.Equal(0, _expired);
    }

    [Fact]
    public void Clear_WipesIt_AndStopsTheTimer()
    {
        Hold("pw");

        _pending.Clear();

        Assert.Null(_pending.Take());
        _timers[0].Timer.Verify(t => t.Dispose(), Times.Once);
        Assert.Equal(0, _expired); // the caller knows
    }

    [Fact]
    public void Withdraw_WipesThatRequest_ButNotANewerOne()
    {
        var first = Hold("first");
        _pending.Withdraw(first);
        Assert.Null(_pending.Take());

        first = Hold("first");
        Hold("second");
        _pending.Withdraw(first);

        Assert.Equal("second", Take());
    }

    [Theory]
    [InlineData("cleared")]
    [InlineData("withdrawn")]
    [InlineData("replaced")]
    [InlineData("timer")]
    [InlineData("too old")]
    public void APasswordNobodyTook_IsOverwritten_NotOnlyDropped(string how)
    {
        // Dropped only, it would stay readable in LogonUI's memory. The copy is private on purpose: look inside.
        var request = Hold("pw");
        var field = typeof(PendingPassword).GetField("_password", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var held = Assert.IsType<char[]>(field.GetValue(_pending));
        Assert.Equal("pw", new string(held));

        switch (how)
        {
            case "cleared":
                _pending.Clear();
                break;
            case "withdrawn":
                _pending.Withdraw(request);
                break;
            case "replaced":
                Hold("newer");
                break;
            case "timer":
                _timers[0].Fire();
                break;
            case "too old":
                _now += PendingPassword.Lifetime * 2;
                _pending.IsWaiting();
                break;
        }

        Assert.Equal(new char[2], held);
    }
}
