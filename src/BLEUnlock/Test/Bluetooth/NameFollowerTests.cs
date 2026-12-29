namespace BLEUnlock.Test.Bluetooth;

/// <summary>
/// Following a phone by the name it reveals (PLAN §4 Risk 4 step 4, D4): a paired iPhone answers its own name
/// over a brief LE connection, so when its rotating address is unknown or has gone quiet, new nearby rotating
/// addresses are asked their name, one at a time, until one gives the followed name.
/// </summary>
public sealed class NameFollowerTests : IDisposable
{
    // Resolvable private addresses (top bits 01), as phones advertise from.
    private const ulong PhoneA = 0x5A1122334401;
    private const ulong PhoneB = 0x5A1122334402;
    private const ulong Other = 0x5A1122334403;
    private const ulong StaticRandom = 0xDA1122334455; // top bits 11
    private const ushort SamsungCompanyId = 0x0075;

    private static readonly FollowedIdentity Phone = new("MyPhone", DeviceNaming.AppleCompanyId);

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeNameReader _reader = new();
    private readonly NameFollower _follower;

    public NameFollowerTests() => _follower = new NameFollower(_reader, () => _now, NoLog.Instance);

    public void Dispose() => _follower.Dispose();

    private static BleSender Random(ulong address) => BleSender.FromAddress(address, BleAddressType.Random);

    private void Hear(ulong address, int rssi = -40, ushort? company = DeviceNaming.AppleCompanyId) =>
        _follower.Observe(new BleAdvertisement(Random(address), "", rssi,
            ManufacturerData: company is { } id ? new Dictionary<ushort, byte[]> { [id] = [0x10, 0x05, 0x01] } : null));

    private void Advance(double seconds) => _now += TimeSpan.FromSeconds(seconds);

    private void PlacePhoneAt(ulong address)
    {
        _follower.SetFollowed([Phone]);
        Hear(address);
        _follower.Tick();
        _reader.Complete(address, Phone.Name);
        Assert.Equal(Phone, _follower.Resolve(Random(address).Id));
    }

    [Fact]
    public void Dispose_CanBeCalledTwice_AndCancelsAReadInProgress()
    {
        var reader = new CancellationRecordingReader();
        var follower = new NameFollower(reader, () => _now, NoLog.Instance);
        _ = follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);

        follower.Dispose();
        follower.Dispose();

        Assert.True(reader.Token.IsCancellationRequested);
    }

    [Theory]
    [InlineData("MyPhone", "it answered")]
    [InlineData(null, "no answer")]
    public async Task ARead_IsLoggedInDetail_WithoutTheAddressOrTheName(string? name, string outcome)
    {
        var log = new Mock<ILog>();
        using var follower = new NameFollower(_reader, () => _now, log.Object);
        var reading = follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);
        Advance(7);

        _reader.Complete(PhoneA, name);
        await reading;

        log.Verify(l => l.Write(LogDetail.Detailed, $"Asked a nearby device for its name, on request: {outcome} after 7 s"), Times.Once);
        log.VerifyNoOtherCalls();
    }

    private sealed class CancellationRecordingReader : IDeviceNameReader
    {
        public CancellationToken Token;

        public Task<DeviceNameRead?> ReadNameAsync(BleSender device, bool includeModel, CancellationToken token)
        {
            Token = token;
            return new TaskCompletionSource<DeviceNameRead?>().Task;
        }
    }

    [Fact]
    public void NothingFollowed_ProbesNothing()
    {
        Hear(PhoneA);
        _follower.Tick();

        Assert.Empty(_reader.Calls);
    }

    [Fact]
    public void UnplacedName_ProbesANearbyRotatingAddress_AndFollowsTheOneThatAnswersIt()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA);

        _follower.Tick();
        Assert.Equal([PhoneA], _reader.Calls);
        Assert.Null(_follower.Resolve(Random(PhoneA).Id));

        _reader.Complete(PhoneA, "MyPhone");

        Assert.Equal(Phone, _follower.Resolve(Random(PhoneA).Id));
    }

    [Fact]
    public void OneProbeAtATime_StrongestFirst()
    {
        _follower.SetFollowed([Phone]);
        Hear(Other, rssi: -60);
        Hear(PhoneA, rssi: -35);

        _follower.Tick();
        _follower.Tick();
        Assert.Equal([PhoneA], _reader.Calls);

        _reader.Complete(PhoneA, "iPhone");
        _follower.Tick();
        Assert.Equal([PhoneA, Other], _reader.Calls);
    }

    [Fact]
    public void AnAddressWithAnotherName_IsNotAskedAgain()
    {
        _follower.SetFollowed([Phone]);
        Hear(Other);
        _follower.Tick();
        _reader.Complete(Other, "iPhone");

        Advance(30);
        Hear(Other);
        _follower.Tick();

        Assert.Equal([Other], _reader.Calls);
        Assert.Null(_follower.Resolve(Random(Other).Id));
    }

    [Fact]
    public void AFailedRead_IsRetriedOnceAfterADelay()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA);
        _follower.Tick();
        _reader.Complete(PhoneA, null);

        _follower.Tick();
        Assert.Single(_reader.Calls);

        Advance(NameFollower.RetryDelay.TotalSeconds);
        Hear(PhoneA);
        _follower.Tick();
        Assert.Equal(2, _reader.Calls.Count);
        _reader.Complete(PhoneA, null);

        Advance(60);
        Hear(PhoneA);
        _follower.Tick();
        Assert.Equal(2, _reader.Calls.Count);
    }

    [Fact]
    public void AReaderThatThrows_CountsAsAFailedRead()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA);
        _follower.Tick();
        _reader.Fail(PhoneA, new InvalidOperationException("radio off"));

        Advance(NameFollower.RetryDelay.TotalSeconds);
        Hear(PhoneA);
        _follower.Tick();

        Assert.Equal(2, _reader.Calls.Count);
    }

    [Fact]
    public void WeakStaleFixedOrOtherMakersAddresses_AreNotAsked()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA, rssi: NameFollower.MinimumProbeRssi - 1);        // too far away
        Hear(StaticRandom);                                             // a fixed address needs no following
        _follower.Observe(new BleAdvertisement(BleSender.FromAddress(PhoneB, BleAddressType.Public), "", -40));
        Hear(Other, company: SamsungCompanyId);                         // not the followed phone's maker

        _follower.Tick();
        Assert.Empty(_reader.Calls);

        Hear(0x4111_1111_1111, company: null);                          // no maker at all
        _follower.Tick();
        Assert.Empty(_reader.Calls);
    }

    [Fact]
    public void AnAddressNotHeardForAMinute_IsNotAsked()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA);
        Advance(NameFollower.CandidateWindow.TotalSeconds + 1);

        _follower.Tick();

        Assert.Empty(_reader.Calls);
    }

    [Fact]
    public void WithoutAKnownMaker_AnyRotatingAddressIsAsked()
    {
        _follower.SetFollowed([new FollowedIdentity("Pixel of Sam")]);
        Hear(PhoneA, company: null);

        _follower.Tick();

        Assert.Equal([PhoneA], _reader.Calls);
    }

    [Fact]
    public void WhileTheFollowedAddressIsHeard_NewAddressesAreLeftAlone()
    {
        PlacePhoneAt(PhoneA);

        Advance(10);
        Hear(PhoneA);
        Hear(Other);
        _follower.Tick();

        Assert.Equal([PhoneA], _reader.Calls);
    }

    [Fact]
    public void WhenTheFollowedAddressGoesQuiet_TheNewAddressIsFoundAndReplacesIt()
    {
        PlacePhoneAt(PhoneA);

        Advance(NameFollower.QuietAfter.TotalSeconds + 1);
        Hear(PhoneB);
        _follower.Tick();
        Assert.Equal([PhoneA, PhoneB], _reader.Calls);
        _reader.Complete(PhoneB, "MyPhone");

        Assert.Equal(Phone, _follower.Resolve(Random(PhoneB).Id));
        Assert.Null(_follower.Resolve(Random(PhoneA).Id));
    }

    [Fact]
    public void SetFollowed_DropsNamesNoLongerFollowed_AndKeepsTheOthers()
    {
        var watch = new FollowedIdentity("Sam's Watch", DeviceNaming.AppleCompanyId);
        PlacePhoneAt(PhoneA);

        _follower.SetFollowed([Phone, watch]);
        Assert.Equal(Phone, _follower.Resolve(Random(PhoneA).Id));

        _follower.SetFollowed([watch]);
        Assert.Null(_follower.Resolve(Random(PhoneA).Id));
    }

    [Fact]
    public void SetFollowed_UsesNamesAlreadyRead_WithoutAskingAgain()
    {
        var sam = new FollowedIdentity("Sam's Phone", DeviceNaming.AppleCompanyId);
        _follower.SetFollowed([Phone]);
        Hear(Other);
        _follower.Tick();
        _reader.Complete(Other, "Sam's Phone");

        _follower.SetFollowed([Phone, sam]);
        _follower.Tick();

        Assert.Equal(sam, _follower.Resolve(Random(Other).Id));
        Assert.Equal([Other], _reader.Calls);
    }

    [Fact]
    public void AnAddressNotHeardForTenMinutes_IsForgotten_SoItIsAskedAgain()
    {
        _follower.SetFollowed([Phone]);
        Hear(Other);
        _follower.Tick();
        _reader.Complete(Other, "iPhone");

        Advance(NameFollower.ForgetAfter.TotalSeconds + 1);
        _follower.Tick(); // forgets it, name and all
        Hear(Other);
        _follower.Tick();

        Assert.Equal([Other, Other], _reader.Calls);
    }

    [Fact]
    public void TheFollowedAddress_StillResolves_WhenHeardAgainAfterBeingForgotten()
    {
        // A phone out of range for longer than ForgetAfter may come back before its address rotates.
        PlacePhoneAt(PhoneA);

        Advance(NameFollower.ForgetAfter.TotalSeconds + 1);
        _follower.Tick();
        Hear(PhoneA);
        _follower.Tick();

        Assert.Equal(Phone, _follower.Resolve(Random(PhoneA).Id));
        Assert.Equal([PhoneA], _reader.Calls); // no second read
    }

    [Fact]
    public async Task AnAddressAdvertisingForTwoMakers_IsAskedForEither_ButHasNoMakerOfItsOwn()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA);
        Hear(PhoneA, company: SamsungCompanyId);

        _follower.Tick();
        Assert.Equal([PhoneA], _reader.Calls); // it advertises with the followed phone's maker, among others
        _reader.Complete(PhoneA, "Galaxy");

        var identifying = _follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);
        _reader.Complete(PhoneA, "Galaxy");
        Assert.Equal(new IdentifiedName("Galaxy", CompanyId: null), await identifying); // which one isn't known
    }

    [Fact]
    public async Task Identify_ReadsTheName_AndTheMaker()
    {
        Hear(PhoneA);

        var identifying = _follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);
        Assert.Equal([PhoneA], _reader.Calls);
        _reader.Complete(PhoneA, "MyPhone", "iPhone19,3");

        Assert.Equal(new IdentifiedName("MyPhone", DeviceNaming.AppleCompanyId, "iPhone19,3"), await identifying);
    }

    [Fact]
    public void OnlyIdentify_AsksForTheModel_BackgroundReadsDont()
    {
        _follower.SetFollowed([Phone]);
        Hear(Other);
        _follower.Tick();
        _reader.Complete(Other, "iPhone");

        _ = _follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);

        Assert.Equal([false, true], _reader.ModelRequested);
    }

    [Fact]
    public async Task ReadsNeverOverlap_TheUsersWaitsForTheBackgroundOne()
    {
        var cancel = TestContext.Current.CancellationToken;
        _follower.SetFollowed([Phone]);
        Hear(Other);
        _follower.Tick();

        var identifying = _follower.IdentifyAsync(Random(PhoneA), cancel);
        Assert.Equal([Other], _reader.Calls);

        _reader.Complete(Other, "iPhone");
        for (var i = 0; i < 250 && _reader.Calls.Count < 2; i++)
            await Task.Delay(20, cancel);
        Assert.Equal([Other, PhoneA], _reader.Calls);
        _reader.Complete(PhoneA, "MyPhone");
        Assert.Equal("MyPhone", (await identifying)!.Name);
    }

    [Fact]
    public async Task AStoppedRead_GivesNothing_AndDoesNotCountAsAnAttempt()
    {
        _follower.SetFollowed([Phone]);
        Hear(PhoneA);
        for (var i = 0; i < NameFollower.MaxAttempts; i++)
        {
            using var stop = new CancellationTokenSource();
            var identifying = _follower.IdentifyAsync(Random(PhoneA), stop.Token);
            await stop.CancelAsync();
            Assert.Null(await identifying);
        }

        _follower.Tick(); // still asked

        Assert.Equal(NameFollower.MaxAttempts + 1, _reader.Calls.Count);
    }

    [Fact]
    public async Task Identify_ReturnsNull_WhenTheNameCantBeRead()
    {
        var identifying = _follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);
        _reader.Complete(PhoneA, null);

        Assert.Null(await identifying);
    }

    [Fact]
    public async Task Identify_PlacesAFollowedName_SoTheAddressNeedsNoSecondRead()
    {
        Hear(PhoneA);
        var identifying = _follower.IdentifyAsync(Random(PhoneA), TestContext.Current.CancellationToken);
        _reader.Complete(PhoneA, "MyPhone");
        await identifying;

        _follower.SetFollowed([Phone]);
        _follower.Tick();

        Assert.Equal(Phone, _follower.Resolve(Random(PhoneA).Id));
        Assert.Single(_reader.Calls);
    }

    [Fact]
    public async Task AReadThatNeverFinishes_IsGivenUp_SoFollowingCarriesOn()
    {
        // A Bluetooth call that ignores cancellation must not stop following for the rest of the session.
        var cancel = TestContext.Current.CancellationToken;
        var reader = new Mock<IDeviceNameReader>();
        reader.SetupSequence(r => r.ReadNameAsync(Random(PhoneA), false, It.IsAny<CancellationToken>()))
            .Returns(new TaskCompletionSource<DeviceNameRead?>().Task) // never finishes, whatever the token
            .ReturnsAsync(new DeviceNameRead(Phone.Name));
        using var follower = new NameFollower(reader.Object, () => _now, NoLog.Instance, readLimit: TimeSpan.FromMilliseconds(100));
        follower.SetFollowed([Phone]);
        void HearPhone() => follower.Observe(new BleAdvertisement(Random(PhoneA), "", -40,
            ManufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [0x10, 0x05, 0x01] }));
        HearPhone();
        follower.Tick(); // the first read hangs

        // Keep ticking, as the app does each second, until the address is asked again (or it never is).
        var giveUp = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (reader.Invocations.Count < 2 && DateTime.UtcNow < giveUp)
        {
            await Task.Delay(20, cancel);
            Advance(NameFollower.RetryDelay.TotalSeconds);
            HearPhone();
            follower.Tick();
        }

        Assert.Equal(2, reader.Invocations.Count);
        Assert.Equal(Phone, follower.Resolve(Random(PhoneA).Id));
    }
}
