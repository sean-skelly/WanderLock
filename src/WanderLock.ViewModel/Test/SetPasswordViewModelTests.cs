namespace WanderLock.ViewModel.Test;

/// <summary>
/// Set Password… (macOS <c>askPassword</c>, U2): asks for the Windows password and stores it.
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
        Assert.Equal("Remove Password", dialog.RemoveText);
    }

    [Fact]
    public void Save_StoresThePassword()
    {
        var dialog = Create();

        Assert.True(dialog.Save("hunter2"));

        _store.Verify(s => s.Save("hunter2"));
        Assert.Equal("", dialog.Error);
    }

    [Fact]
    public void Save_RefusesAnEmptyPassword_WithAMessage()
    {
        var dialog = Create();

        Assert.False(dialog.Save(""));

        _store.Verify(s => s.Save(It.IsAny<string>()), Times.Never);
        Assert.Equal("Enter a password.", dialog.Error);
        Assert.Null(dialog.Failure);
    }

    [Fact]
    public void Save_ReportsAStorageFailure()
    {
        _store.Setup(s => s.Save(It.IsAny<string>())).Throws(new IOException("disk full"));
        var dialog = Create();

        Assert.False(dialog.Save("hunter2"));

        Assert.Equal("The password could not be saved: disk full", dialog.Error);
        Assert.Equal("disk full", dialog.Failure?.Message);
    }

    [Fact]
    public void AFailure_IsForgotten_OnceItWorks()
    {
        _store.SetupSequence(s => s.Save(It.IsAny<string>())).Throws(new IOException("disk full")).Pass();
        var dialog = Create();

        Assert.False(dialog.Save("hunter2"));
        Assert.True(dialog.Save("hunter2"));

        Assert.Null(dialog.Failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Remove_IsOffered_WhileAPasswordIsStored(bool hasPassword)
    {
        _store.SetupGet(s => s.HasPassword).Returns(hasPassword);

        Assert.Equal(hasPassword, Create().CanRemove);
    }

    [Fact]
    public void Remove_ForgetsThePassword()
    {
        var dialog = Create();

        Assert.True(dialog.Remove());

        _store.Verify(s => s.Clear(), Times.Once);
        Assert.Equal("", dialog.Error);
    }

    [Fact]
    public void Remove_ReportsAStorageFailure()
    {
        _store.Setup(s => s.Clear()).Throws(new UnauthorizedAccessException("denied"));
        var dialog = Create();

        Assert.False(dialog.Remove());

        Assert.Equal("The password could not be removed: denied", dialog.Error);
        Assert.Equal("denied", dialog.Failure?.Message);
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new SetPasswordViewModel(null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new SetPasswordViewModel(_store.Object, null!));
    }
}
