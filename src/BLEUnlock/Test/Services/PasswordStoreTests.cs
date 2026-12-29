using System.Text;

namespace BLEUnlock.Test.Services;

/// <summary>
/// The stored Windows password (macOS: Keychain, U2), encrypted for the user's account (DPAPI in the app,
/// <see cref="XorProtector"/> here). The app decrypts it only to hand it to the sign-in plug-in.
/// </summary>
public sealed class PasswordStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"BLEUnlockWin.Tests.{Guid.NewGuid():N}");
    private readonly XorProtector _protector = new();
    private string FilePath => Path.Combine(_folder, "sub", "password.bin");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private readonly Mock<ILog> _log = new();
    private PasswordStore Create() => new(FilePath, _protector, _log.Object);

    [Fact]
    public void Empty_AtFirst()
    {
        var store = Create();

        Assert.False(store.HasPassword);
        Assert.Null(store.Read());
    }

    [Fact]
    public void Save_ThenRead_GivesThePasswordBack_AlsoInANewInstance()
    {
        Create().Save("pässwörd 123");

        var store = Create();
        Assert.True(store.HasPassword);
        Assert.Equal("pässwörd 123", store.Read());
    }

    [Fact]
    public void TheFile_HoldsOnlyTheEncryptedPassword()
    {
        Create().Save("secret-password");

        var bytes = File.ReadAllBytes(FilePath);
        Assert.DoesNotContain("secret-password", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("secret-password", Encoding.Unicode.GetString(bytes));
        Assert.Equal("secret-password", Encoding.UTF8.GetString(_protector.Unprotect(bytes)));
    }

    [Fact]
    public void Save_Replaces_AndClear_Removes()
    {
        var store = Create();
        store.Save("first");
        store.Save("second");
        Assert.Equal("second", store.Read());

        store.Clear();

        Assert.False(store.HasPassword);
        Assert.Null(store.Read());
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void StoringAndRemovingThePassword_IsLogged_WithoutIt()
    {
        var store = Create();
        store.Clear(); // nothing to remove
        store.Save("secret");
        store.Clear();

        Assert.Equal(["A password was stored", "The stored password was removed"], _log.Invocations.Select(i => (string)i.Arguments[1]!));
    }

    [Fact]
    public void APasswordThatCannotBeStored_IsLogged()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "sub"), "a file where the folder belongs");

        Assert.ThrowsAny<IOException>(() => Create().Save("secret"));

        var line = (string)Assert.Single(_log.Invocations).Arguments[1]!;
        Assert.StartsWith("Storing the password failed: ", line);
        Assert.DoesNotContain("secret", line);
    }

    [Fact]
    public void Read_ReturnsNull_WhenItCantBeDecrypted()
    {
        // e.g. a file copied from another account, or after the account's keys changed
        Create().Save("secret");
        _protector.Fail = true;

        Assert.Null(Create().Read());
    }

    [Fact]
    public void AnUnreadablePassword_IsLoggedOnce_UntilItWorksAgain()
    {
        // While the PC is locked the app tries every second.
        var store = Create();
        store.Save("secret");
        _protector.Fail = true;
        store.Read();
        store.Read();
        _log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(m => m.StartsWith("The stored password can't be read: CryptographicException"))), Times.Once);

        _protector.Fail = false;
        store.Read();
        _protector.Fail = true;
        store.Read();

        Assert.Equal(2, _log.Invocations.Count(i => ((string)i.Arguments[1]!).StartsWith("The stored password can't be read")));
    }

    [Fact]
    public void NoPassword_IsNotAProblem()
    {
        Create().Read();

        _log.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Save_RejectsAnEmptyPassword(string? password)
    {
        Assert.ThrowsAny<ArgumentException>(() => Create().Save(password!));
    }

    [Fact]
    public void Constructor_RequiresItsArguments()
    {
        Assert.ThrowsAny<ArgumentException>(() => new PasswordStore("", _protector, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new PasswordStore(FilePath, null!, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new PasswordStore(FilePath, _protector, null!));
    }
}
