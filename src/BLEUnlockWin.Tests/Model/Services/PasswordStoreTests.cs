using System.IO;
using System.Text;
using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// The stored Windows password (macOS: Keychain, U2), encrypted for the user's account (DPAPI in the app,
/// <see cref="XorProtector"/> here). The app decrypts it only to hand it to the sign-in plug-in.
/// </summary>
public class PasswordStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"BLEUnlockWin.Tests.{Guid.NewGuid():N}");
    private readonly XorProtector _protector = new();
    private string FilePath => Path.Combine(_folder, "sub", "password.bin");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private PasswordStore Create() => new(FilePath, _protector);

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
    public void Read_ReturnsNull_WhenItCantBeDecrypted()
    {
        // e.g. a file copied from another account, or after the account's keys changed
        Create().Save("secret");
        _protector.Fail = true;

        Assert.Null(Create().Read());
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
        Assert.ThrowsAny<ArgumentException>(() => new PasswordStore("", _protector));
        Assert.Throws<ArgumentNullException>(() => new PasswordStore(FilePath, null!));
    }
}
