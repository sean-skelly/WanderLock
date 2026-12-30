namespace WanderLock.Test;

/// <summary>
/// A source that reports to exactly one listener keeps its callbacks in a <see cref="SingleListener{T}"/>:
/// a second listener is refused, and disposing the handle stops the callbacks.
/// </summary>
public sealed class SingleListenerTests
{
    [Fact]
    public void BeforeAnyoneListens_ThereAreNoCallbacks()
    {
        var listener = new SingleListener<Action>();

        Assert.Null(listener.Current);
    }

    [Fact]
    public void Listen_MakesTheCallbacksCurrent()
    {
        var listener = new SingleListener<(Action First, Action<int> Second)>();
        var calls = new List<string>();

        using var handle = listener.Listen((() => calls.Add("first"), n => calls.Add($"second {n}")));
        listener.Current.First?.Invoke();
        listener.Current.Second?.Invoke(2);

        Assert.Equal(["first", "second 2"], calls);
    }

    [Fact]
    public void ASecondListener_IsRefused()
    {
        var listener = new SingleListener<Action>();
        using var first = listener.Listen(() => { });

        Assert.Throws<InvalidOperationException>(() => listener.Listen(() => { }));
    }

    [Fact]
    public void DisposingTheHandle_StopsTheCallbacks_AndLetsAnotherListen()
    {
        var listener = new SingleListener<Action>();
        var handle = listener.Listen(() => { });

        handle.Dispose();

        Assert.Null(listener.Current);
        using var next = listener.Listen(() => { });
        Assert.NotNull(listener.Current);
    }

    [Fact]
    public void AnOldHandle_DisposedAgain_DoesNotStopTheNextListener()
    {
        var listener = new SingleListener<Action>();
        var old = listener.Listen(() => { });
        old.Dispose();
        Action next = () => { };
        using var current = listener.Listen(next);

        old.Dispose();

        Assert.Same(next, listener.Current);
    }

    [Fact]
    public void Listen_RequiresCallbacks()
    {
        Assert.Throws<ArgumentNullException>(() => new SingleListener<Action>().Listen(null!));
    }
}
