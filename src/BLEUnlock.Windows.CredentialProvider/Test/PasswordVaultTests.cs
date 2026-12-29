using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace BLEUnlock.Windows.CredentialProvider.Test;

/// <summary>
/// Where the plug-in keeps the Windows passwords (PLAN §6 decision 18): one file per user, which only SYSTEM and
/// administrators can open. A program running as the user must not be able to read the password, or it could use it to
/// become administrator.
/// </summary>
public sealed class PasswordVaultTests : IDisposable
{
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!;
    private static readonly SecurityIdentifier Alex = new("S-1-5-21-1-2-3-1001");
    private static readonly SecurityIdentifier Kim = new("S-1-5-21-1-2-3-1002");
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));

    private string Passwords => Path.Combine(_folder, "data");

    private string FileOf(SecurityIdentifier user) => Path.Combine(Passwords, user.Value + ".bin");

    /// <summary>A vault these tests can read back from, though they don't run as SYSTEM.</summary>
    private PasswordVault Readable() => new(Passwords, owner: null, extraAccess: Me);

    /// <summary>The files as the app makes them, except for their owner: only an administrator can set that.</summary>
    private PasswordVault Real() => new(Passwords, owner: null);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static string Text(char[]? password) => password is null ? "(none)" : new string(password);

    [Fact]
    public void Empty_AtFirst()
    {
        Assert.False(Readable().Has(Alex));
        Assert.Null(Readable().Read(Alex));
    }

    [Fact]
    public void Save_ThenRead_GivesThePasswordBack_AlsoInAnotherInstance()
    {
        Readable().Save(Alex, "pässwörd 🔑");

        Assert.True(Readable().Has(Alex));
        Assert.Equal("pässwörd 🔑", Text(Readable().Read(Alex)));
    }

    [Fact]
    public void EachUser_HasTheirOwn()
    {
        Readable().Save(Alex, "one");
        Assert.False(Readable().Has(Kim));
        Readable().Save(Kim, "two");

        Assert.Equal("one", Text(Readable().Read(Alex)));
        Assert.Equal("two", Text(Readable().Read(Kim)));
    }

    [Fact]
    public void Save_ReplacesTheOldOne()
    {
        Readable().Save(Alex, "a much longer first password");
        Readable().Save(Alex, "second");

        Assert.Equal("second", Text(Readable().Read(Alex)));
    }

    [Fact]
    public void AProgramRunningAsTheUser_CannotReadThePassword_ButSeesThatThereIsOne()
    {
        if (Environment.IsPrivilegedProcess)
            Assert.Skip("Run without administrator rights: this is about programs that have none.");

        Real().Save(Me, "secret"); // the user's own password

        Assert.True(Real().Has(Me)); // the tray menu shows whether a password is set
        Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllBytes(FileOf(Me)));
        Assert.Null(Real().Read(Me));
    }

    [Fact]
    public void OnlySystemAndAdministrators_HaveAccess_AndNothingIsInherited()
    {
        Real().Save(Alex, "secret");

        var security = new FileInfo(FileOf(Alex)).GetAccessControl(AccessControlSections.Access);
        Assert.True(security.AreAccessRulesProtected);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        Assert.All(rules, rule => Assert.Equal(AccessControlType.Allow, rule.AccessControlType));
        Assert.Equal([LocalSystem.Value, Administrators.Value], rules.Select(rule => rule.IdentityReference.Value).Order());
    }

    [Fact]
    public void Save_DoesNotKeepTheAccessRules_OfAFileThatWasThere()
    {
        Directory.CreateDirectory(Passwords);
        File.WriteAllText(FileOf(Alex), "readable by everyone here");

        Real().Save(Alex, "secret");

        Assert.True(new FileInfo(FileOf(Alex)).GetAccessControl(AccessControlSections.Access).AreAccessRulesProtected);
    }

    [Fact]
    public void OnThisComputer_AdministratorsOwnTheFiles_InTheAdminOnlyFolder()
    {
        // An owner may always change the access rules: a file owned by the user would be open to the user's programs.
        var vault = PasswordVault.ForThisComputer();

        Assert.Equal(Administrators, vault.Owner);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BLEUnlockWin", "data"),
            vault.Folder);
    }

    [Fact]
    public void TheFile_IsEncrypted_SoACopyOfItIsNoUseOnAnotherPC()
    {
        Readable().Save(Alex, "secret-password");

        var bytes = File.ReadAllBytes(FileOf(Alex));
        Assert.DoesNotContain("secret-password", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("secret-password", Encoding.Unicode.GetString(bytes));
    }

    [Fact]
    public void ADamagedFile_CountsAsNoPassword()
    {
        Readable().Save(Alex, "secret");
        File.WriteAllBytes(FileOf(Alex), [1, 2, 3]);

        Assert.Null(Readable().Read(Alex));

        File.WriteAllBytes(FileOf(Alex), []);
        Assert.Null(Readable().Read(Alex));
    }

    [Fact]
    public void Clear_RemovesOnlyThatUsers()
    {
        Readable().Clear(Alex); // nothing there yet: fine
        Readable().Save(Alex, "one");
        Readable().Save(Kim, "two");

        Readable().Clear(Alex);

        Assert.False(Readable().Has(Alex));
        Assert.True(Readable().Has(Kim));
    }

    [Fact]
    public void ClearAll_RemovesEveryones()
    {
        Readable().ClearAll(); // nothing there yet: fine
        Readable().Save(Alex, "one");
        Readable().Save(Kim, "two");

        Readable().ClearAll();

        Assert.False(Directory.Exists(Passwords));
    }

    [Fact]
    public void Save_RefusesAnEmptyOrOverlongPassword()
    {
        Assert.ThrowsAny<ArgumentException>(() => Readable().Save(Alex, ""));
        Assert.ThrowsAny<ArgumentException>(() => Readable().Save(Alex, new string('x', PasswordVault.MaxPasswordLength + 1)));
        Assert.False(Readable().Has(Alex));

        Readable().Save(Alex, new string('x', PasswordVault.MaxPasswordLength));
        Assert.Equal(PasswordVault.MaxPasswordLength, Readable().Read(Alex)!.Length);
    }
}
