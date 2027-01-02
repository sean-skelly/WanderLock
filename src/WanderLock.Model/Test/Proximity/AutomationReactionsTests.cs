using System.Reflection;

namespace WanderLock.Test.Proximity;

/// <summary>
/// <see cref="AutomationReactions"/> tells the parts that react to automation and unlocking (the status line,
/// notifications, media, the event script, update checks) what happened: each part in a written order, and one part
/// failing doesn't keep the news from the others.
/// </summary>
public class AutomationReactionsTests
{
    private static readonly AwayAction Locked =
        new(AwayReason.Away, AwayOutcome.SessionLocked, Device: null, Rssi: -85);
    private static readonly PresenceUpdate Returned =
        new(IsBack: true, IsAway: false, Device: null, Rssi: -50);
    private static readonly DelayedAwayAction Delayed = new(LockDelay.PcInUse, AwayReason.Away, AwayOutcome.SessionLocked, Device: null, Rssi: -85);
    private static readonly UnlockRequest Request = new(Device: null, Rssi: -55, IsSimulated: false);

    private static readonly UnlockAnswer NoAnswer = new(UnlockRequestResult.NoAnswer);
    private static readonly UnlockAnswer Rejected = new(UnlockRequestResult.PasswordRejected, "wrong password");

    /// <summary>A value for each kind of detail, to tell every news of the interface, also news added later.</summary>
    private static readonly Dictionary<Type, object> Details = new()
    {
        [typeof(AwayAction)] = Locked,
        [typeof(DelayedAwayAction)] = Delayed,
        [typeof(PresenceUpdate)] = Returned,
        [typeof(bool)] = true,
        [typeof(UnlockRequest)] = Request,
        [typeof(UnlockAnswer)] = NoAnswer,
        [typeof(UnlockObstacle)] = UnlockObstacle.TurnedOff,
        [typeof(NoLockReason)] = NoLockReason.AlreadyDone,
        [typeof(Guid?)] = Guid.Empty,
    };

    private readonly List<string> _calls = [];
    private readonly List<Exception> _failures = [];

    private Mock<IAutomationReaction> Part(string name)
    {
        var part = new Mock<IAutomationReaction>();
        part.Setup(p => p.UnlockedManually()).Callback(() => _calls.Add(name));
        return part;
    }

    private static void Tell(AutomationReactions reactions, MethodInfo news) =>
        news.Invoke(reactions, [.. news.GetParameters().Select(p => Details[p.ParameterType])]);

    [Fact]
    public void EachPart_HearsTheNews_InTheGivenOrder()
    {
        var parts = new[] { Part("status"), Part("notifier"), Part("media") };
        var reactions = new AutomationReactions(parts.Select(p => p.Object), _failures.Add);

        reactions.UnlockedManually();

        Assert.Equal(["status", "notifier", "media"], _calls);
    }

    [Fact]
    public void EveryKindOfNews_ReachesThePart_WithItsDetails()
    {
        var part = new Mock<IAutomationReaction>();
        var reactions = new AutomationReactions([part.Object], _failures.Add);

        reactions.AutomaticallyLocked(Locked);
        reactions.LockDelayed(Delayed);
        reactions.UserReturned(Returned, Locked, wokeDisplay: true);
        reactions.NotLocked(NoLockReason.AlreadyDone, null);
        reactions.SessionLocked(byApp: true, userHadLeft: false);
        reactions.UnlockHeldBack(UnlockObstacle.TurnedOff);
        reactions.LockedDisplayWoken(isSimulated: true);
        reactions.DisplayLeftOn();
        reactions.SessionUnlocked();
        reactions.UnlockRequested(Request);
        reactions.UnlockNotSent(NoAnswer);
        reactions.Unlocked(Request);
        reactions.UnlockedManually();
        reactions.PasswordMissing();
        reactions.PasswordRejected(Rejected);

        part.Verify(p => p.AutomaticallyLocked(Locked), Times.Once);
        part.Verify(p => p.LockDelayed(Delayed), Times.Once);
        part.Verify(p => p.UserReturned(Returned, Locked, true), Times.Once);
        part.Verify(p => p.NotLocked(NoLockReason.AlreadyDone, null), Times.Once);
        part.Verify(p => p.SessionLocked(true, false), Times.Once);
        part.Verify(p => p.UnlockHeldBack(UnlockObstacle.TurnedOff), Times.Once);
        part.Verify(p => p.LockedDisplayWoken(true), Times.Once);
        part.Verify(p => p.DisplayLeftOn(), Times.Once);
        part.Verify(p => p.SessionUnlocked(), Times.Once);
        part.Verify(p => p.UnlockRequested(Request), Times.Once);
        part.Verify(p => p.UnlockNotSent(NoAnswer), Times.Once);
        part.Verify(p => p.Unlocked(Request), Times.Once);
        part.Verify(p => p.UnlockedManually(), Times.Once);
        part.Verify(p => p.PasswordMissing(), Times.Once);
        part.Verify(p => p.PasswordRejected(Rejected), Times.Once);
        part.VerifyNoOtherCalls();
        Assert.Empty(_failures);
    }

    [Fact]
    public void EveryMethodOfTheInterface_IsPassedOn()
    {
        // The interface's methods do nothing by default, so one that AutomationReactions forgets to pass on would
        // compile and be lost without a sound. This finds it, also for news added later.
        foreach (var news in typeof(IAutomationReaction).GetMethods())
        {
            var part = new Mock<IAutomationReaction>();
            var reactions = new AutomationReactions([part.Object], _failures.Add);

            Tell(reactions, news);

            Assert.True(part.Invocations.Count == 1, $"{news.Name} is not passed on to the parts");
            Assert.Equal(news.Name, part.Invocations[0].Method.Name);
        }
        Assert.Empty(_failures);
    }

    [Fact]
    public void APart_MayLeaveOutAnyNews()
    {
        var reactions = new AutomationReactions([new PartWithoutInterest()], _failures.Add);

        foreach (var news in typeof(IAutomationReaction).GetMethods())
            Tell(reactions, news);

        Assert.Empty(_failures);
    }

    /// <summary>Not a mock, which would answer in place of the interface's own methods.</summary>
    private sealed class PartWithoutInterest : IAutomationReaction;

    [Fact]
    public void APartThatFails_DoesNotKeepTheNewsFromTheOthers_AndIsReported() // LOCK-30
    {
        var failing = Part("notifier");
        var problem = new InvalidOperationException("toast service gone");
        failing.Setup(p => p.UnlockedManually()).Throws(problem);
        var parts = new[] { Part("status"), failing, Part("media") };
        var reactions = new AutomationReactions(parts.Select(p => p.Object), _failures.Add);

        reactions.UnlockedManually();

        Assert.Equal(["status", "media"], _calls);
        Assert.Same(problem, Assert.Single(_failures));
    }

    [Fact]
    public void ThePartsAreKept_InTheGivenOrder()
    {
        var first = Mock.Of<IAutomationReaction>();
        var second = Mock.Of<IAutomationReaction>();

        var reactions = new AutomationReactions([first, second], _failures.Add);

        Assert.Equal([first, second], reactions.Parts);
    }

    [Fact]
    public void None_HasNoParts()
    {
        var none = Assert.IsType<AutomationReactions>(AutomationReactions.None);

        none.UnlockedManually();

        Assert.Empty(none.Parts);
    }

    [Fact]
    public void Constructor_RejectsMissingParts()
    {
        Assert.Throws<ArgumentNullException>(() => new AutomationReactions(null!, _failures.Add));
        Assert.Throws<ArgumentNullException>(() => new AutomationReactions([Mock.Of<IAutomationReaction>(), null!], _failures.Add));
        Assert.Throws<ArgumentNullException>(() => new AutomationReactions([], null!));
    }
}
