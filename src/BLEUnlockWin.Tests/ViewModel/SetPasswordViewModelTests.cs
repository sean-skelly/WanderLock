using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.ViewModel;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// Set Password… (macOS <c>askPassword</c>, U2): asks for the Windows password, stores it encrypted, and is
/// asked for at launch when unlocking needs it and none is stored.
/// </summary>
public class SetPasswordViewModelTests
{
    private readonly Mock<IPasswordStore> _store = new();

    private SetPasswordViewModel Create() => new(_store.Object, TestStrings.English);

    [Fact]
    public void Texts_FollowTheMac_AndMentionThePin()
    {
        var dialog = Create();

        Assert.Equal("Set Password…", dialog.Title);
        Assert.Equal("Enter password to unlock the lock screen.", dialog.Prompt);
        Assert.Contains("not your PIN", dialog.Info);
        Assert.Equal("OK", dialog.OkText);
        Assert.Equal("Cancel", dialog.CancelText);
    }

    [Fact]
    public void Save_StoresThePassword()
    {
        var dialog = Create();

        Assert.True(dialog.Save("hunter2"));

        _store.Verify(s => s.Save("hunter2"));
        Assert.Null(dialog.Error);
    }

    [Fact]
    public void Save_RefusesAnEmptyPassword_WithAMessage()
    {
        var dialog = Create();

        Assert.False(dialog.Save(""));

        _store.Verify(s => s.Save(It.IsAny<string>()), Times.Never);
        Assert.Equal("Enter a password.", dialog.Error);
    }

    [Fact]
    public void Save_ReportsAStorageFailure()
    {
        _store.Setup(s => s.Save(It.IsAny<string>())).Throws(new System.IO.IOException("disk full"));
        var dialog = Create();

        Assert.False(dialog.Save("hunter2"));

        Assert.Equal("The password could not be saved: disk full", dialog.Error);
    }

    [Theory]
    // unlock enabled, wake without unlocking, plug-in installed, password stored -> ask
    [InlineData(true, false, true, false, true)]
    [InlineData(true, false, true, true, false)]  // already stored
    [InlineData(false, false, true, false, false)] // unlocking disabled
    [InlineData(true, true, true, false, false)]  // wake without unlocking never types the password
    [InlineData(true, false, false, false, false)] // no sign-in plug-in yet: nothing could use it
    public void ShouldAskAtLaunch_AsOnTheMac(bool unlockEnabled, bool wakeWithoutUnlocking, bool unlockAvailable,
        bool hasPassword, bool expected)
    {
        var settings = new Settings { UnlockEnabled = unlockEnabled, WakeWithoutUnlocking = wakeWithoutUnlocking };
        _store.SetupGet(s => s.HasPassword).Returns(hasPassword);

        Assert.Equal(expected, SetPasswordViewModel.ShouldAskAtLaunch(settings, _store.Object, unlockAvailable));
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new SetPasswordViewModel(null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new SetPasswordViewModel(_store.Object, null!));
    }
}
