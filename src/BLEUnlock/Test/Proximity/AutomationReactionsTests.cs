namespace BLEUnlock.Test.Proximity;

/// <summary>
/// <see cref="AutomationReactions"/> tells the parts that react to automation and unlocking (the status line,
/// notifications, media, the event script, update checks) what happened: each part in a written order, and one part
/// failing doesn't keep the news from the others.
/// </summary>
public class AutomationReactionsTests
{
    private static readonly AutomaticLock Locked =
        new(ProximityLockReason.Away, LockOutcome.SessionLocked, Device: null, Rssi: -85);
    private static readonly PresenceUpdate Returned =
        new(ShouldUnlock: true, ShouldLock: false, Device: null, Rssi: -50);
    private static readonly UnlockRequest Request = new(Device: null, Rssi: -55, IsSimulated: false);

    private readonly List<string> _calls = [];
    private readonly List<Exception> _failures = [];

    private Mock<IAutomationReaction> Part(string name)
    {
        var part = new Mock<IAutomationReaction>();
        part.Setup(p => p.Intruded()).Callback(() => _calls.Add(name));
        return part;
    }

    [Fact]
    public void EachPart_HearsTheNews_InTheGivenOrder()
    {
        var parts = new[] { Part("status"), Part("notifier"), Part("media") };
        var reactions = new AutomationReactions(parts.Select(p => p.Object), _failures.Add);

        reactions.Intruded();

        Assert.Equal(["status", "notifier", "media"], _calls);
    }

    [Fact]
    public void EveryKindOfNews_ReachesThePart_WithItsDetails()
    {
        var part = new Mock<IAutomationReaction>();
        var reactions = new AutomationReactions([part.Object], _failures.Add);

        reactions.AutomaticallyLocked(Locked);
        reactions.UserReturned(Returned);
        reactions.ManuallyLocked(LockOutcome.SessionLocked);
        reactions.SessionLocked(LockKind.Manual);
        reactions.SessionUnlocked();
        reactions.UnlockRequested(Request);
        reactions.Unlocked(Request);
        reactions.Intruded();
        reactions.PasswordMissing();
        reactions.PasswordRejected();

        part.Verify(p => p.AutomaticallyLocked(Locked), Times.Once);
        part.Verify(p => p.UserReturned(Returned), Times.Once);
        part.Verify(p => p.ManuallyLocked(LockOutcome.SessionLocked), Times.Once);
        part.Verify(p => p.SessionLocked(LockKind.Manual), Times.Once);
        part.Verify(p => p.SessionUnlocked(), Times.Once);
        part.Verify(p => p.UnlockRequested(Request), Times.Once);
        part.Verify(p => p.Unlocked(Request), Times.Once);
        part.Verify(p => p.Intruded(), Times.Once);
        part.Verify(p => p.PasswordMissing(), Times.Once);
        part.Verify(p => p.PasswordRejected(), Times.Once);
        part.VerifyNoOtherCalls();
        Assert.Empty(_failures);
    }

    [Fact]
    public void EveryMethodOfTheInterface_IsPassedOn()
    {
        // The interface's methods do nothing by default, so one that AutomationReactions forgets to pass on would
        // compile and be lost without a sound. This finds it, also for news added later.
        var details = new Dictionary<Type, object>
        {
            [typeof(AutomaticLock)] = Locked,
            [typeof(PresenceUpdate)] = Returned,
            [typeof(UnlockRequest)] = Request,
            [typeof(LockOutcome)] = LockOutcome.SessionLocked,
            [typeof(LockKind)] = LockKind.Manual,
        };

        foreach (var news in typeof(IAutomationReaction).GetMethods())
        {
            var part = new Mock<IAutomationReaction>();
            var reactions = new AutomationReactions([part.Object], _failures.Add);

            news.Invoke(reactions, [.. news.GetParameters().Select(p => details[p.ParameterType])]);

            Assert.True(part.Invocations.Count == 1, $"{news.Name} is not passed on to the parts");
            Assert.Equal(news.Name, part.Invocations[0].Method.Name);
        }
        Assert.Empty(_failures);
    }

    [Fact]
    public void APartThatFails_DoesNotKeepTheNewsFromTheOthers_AndIsReported()
    {
        var failing = Part("notifier");
        var problem = new InvalidOperationException("toast service gone");
        failing.Setup(p => p.Intruded()).Throws(problem);
        var parts = new[] { Part("status"), failing, Part("media") };
        var reactions = new AutomationReactions(parts.Select(p => p.Object), _failures.Add);

        reactions.Intruded();

        Assert.Equal(["status", "media"], _calls);
        Assert.Same(problem, Assert.Single(_failures));
    }

    [Fact]
    public void ThePartsAreKept_InTheGivenOrder()
    {
        var first = Mock.Of<IAutomationReaction>();
        var second = Mock.Of<IAutomationReaction>();

        var reactions = new AutomationReactions([first, second]);

        Assert.Equal([first, second], reactions.Parts);
    }

    [Fact]
    public void None_HasNoParts()
    {
        var none = Assert.IsType<AutomationReactions>(AutomationReactions.None);

        none.Intruded();

        Assert.Empty(none.Parts);
    }

    [Fact]
    public void Constructor_RejectsMissingParts()
    {
        Assert.Throws<ArgumentNullException>(() => new AutomationReactions(null!));
        Assert.Throws<ArgumentNullException>(() => new AutomationReactions([Mock.Of<IAutomationReaction>(), null!]));
    }
}
