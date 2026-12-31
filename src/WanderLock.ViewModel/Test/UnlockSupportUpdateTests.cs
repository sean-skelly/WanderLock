namespace WanderLock.ViewModel.Test;

/// <summary>
/// The notification that says that this app carries a newer sign-in plug-in than the installed one: shown once for each
/// version, and a click on it does the same as Update Unlock Support….
/// </summary>
public sealed class UnlockSupportUpdateTests : IDisposable
{
    private readonly InMemorySettingsStore _store = new();
    private readonly Mock<IUnlockSupport> _support = new();
    private readonly Mock<IToastNotifier> _toasts = new();
    private readonly Mock<ITrayHost> _host = new();
    private Action? _click;
    private UnlockSupportUpdate _update;

    public UnlockSupportUpdateTests()
    {
        _toasts.Setup(t => t.Show(UnlockSupportUpdate.ToastTag, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Action?>()))
            .Callback<string, string, string, Action?>((_, _, _, clicked) => _click = clicked);
        _support.SetupGet(s => s.IsInstalled).Returns(true);
        _support.SetupGet(s => s.HasUpdate).Returns(true);
        _support.SetupGet(s => s.CarriedVersion).Returns(new Version(1, 0, 1));
        _update = Create();
    }

    private UnlockSupportUpdate Create() =>
        new(_support.Object, new SettingsService(_store, NoLog.Instance), _host.Object, _toasts.Object, TestStrings.English);

    public void Dispose() => _update.Dispose();

    /// <summary>Quit the app and start it again: only what was saved is still known.</summary>
    private void Restart()
    {
        _update.Dispose();
        _update = Create();
        _update.Start();
    }

    private void VerifyShown(string text, int times) =>
        _toasts.Verify(t => t.Show(UnlockSupportUpdate.ToastTag, "WanderLock", text, It.IsAny<Action?>()), Times.Exactly(times));

    private void VerifyNothingShown() =>
        _toasts.Verify(t => t.Show(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Action?>()), Times.Never());

    private void Click() => _click!.Invoke();

    [Fact]
    public void ANewerPlugIn_IsAnnounced_WhenTheAppStarts() // UPD-27
    {
        _update.Start();

        VerifyShown("An update for unlock support is available.", 1);
    }

    [Fact]
    public void WhenTheAppCantUnlockWithoutIt_TheNotificationSaysSo() // UPD-27
    {
        _support.SetupGet(s => s.RequiresUpdate).Returns(true);

        _update.Start();

        VerifyShown("Unlocking doesn't work until you update unlock support.", 1);
        VerifyShown("An update for unlock support is available.", 0);
    }

    [Fact]
    public void EachVersion_IsAnnouncedOnce_EvenAfterARestart() // UPD-27
    {
        _update.Start();
        Restart();
        VerifyShown("An update for unlock support is available.", 1);

        _support.SetupGet(s => s.CarriedVersion).Returns(new Version(1, 0, 2));
        Restart();
        VerifyShown("An update for unlock support is available.", 2);
    }

    [Fact]
    public void WithoutAnUpdate_NothingIsAnnounced() // UPD-27: also before unlock support is installed
    {
        _support.SetupGet(s => s.HasUpdate).Returns(false);

        _update.Start();

        VerifyNothingShown();
    }

    [Fact]
    public void AnUpdateThatComesAfterAnInstall_IsStillAnnounced()
    {
        _support.SetupGet(s => s.HasUpdate).Returns(false);
        _update.Start();

        _support.SetupGet(s => s.HasUpdate).Returns(true); // a newer copy of the app
        Restart();

        VerifyShown("An update for unlock support is available.", 1);
    }

    [Fact]
    public void Clicking_DoesTheSameAsTheMenu() // UPD-28
    {
        _update.Start();

        Click();

        _host.Verify(h => h.InstallUnlockSupport(), Times.Once());
    }

    [Fact]
    public void ClickingLate_ChangesNothing_IfItIsUpToDateOrRemovedByThen() // UPD-28
    {
        _update.Start();
        _support.SetupGet(s => s.HasUpdate).Returns(false);

        Click();

        _host.Verify(h => h.InstallUnlockSupport(), Times.Never());
    }

    [Fact]
    public void UpdatingFromTheMenu_RemovesTheNotification()
    {
        _update.Start();
        _toasts.Invocations.Clear();

        _update.Run();

        _toasts.Verify(t => t.Remove(UnlockSupportUpdate.ToastTag), Times.Once());
        _host.Verify(h => h.InstallUnlockSupport(), Times.Once());
    }

    [Fact]
    public void TheNotification_GoesWhenTheAppQuits_AndAtTheNextStart() // UPD-26
    {
        _update.Start();
        _toasts.Verify(t => t.Remove(UnlockSupportUpdate.ToastTag), Times.Once()); // left by a run that crashed

        _update.Dispose();
        _update.Dispose(); // again is harmless
        _toasts.Verify(t => t.Remove(UnlockSupportUpdate.ToastTag), Times.Exactly(2));
    }
}
