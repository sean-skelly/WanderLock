using System.Security.Principal;
using WanderLock.Windows.CredentialProvider;

namespace WanderLock.Windows.Test;

/// <summary>
/// One user's Windows password as the app sees it: whether there is one, and, in an elevated copy, storing and removing it.
/// The files themselves are tested with the plug-in, which reads them.
/// </summary>
public sealed class WindowsPasswordStoreTests : IDisposable
{
    private static readonly SecurityIdentifier Alex = new("S-1-5-21-1-2-3-1001");
    private static readonly SecurityIdentifier Kim = new("S-1-5-21-1-2-3-1002");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "WanderLockTests", Guid.NewGuid().ToString("N"));

    private WindowsPasswordStore Store(SecurityIdentifier user) =>
        new(_folder, user, owner: null, extraAccess: WindowsIdentity.GetCurrent().User);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Save_IsWhatThePlugInReads()
    {
        Store(Alex).Save("secret");

        Assert.True(Store(Alex).HasPassword);
        Assert.False(Store(Kim).HasPassword);
        Assert.Equal("secret", new string(new PasswordVault(_folder, owner: null).Read(Alex)));
    }

    [Fact]
    public void Clear_RemovesThisUsers_AndClearAll_Everyones()
    {
        Store(Alex).Save("one");
        Store(Kim).Save("two");

        Store(Alex).Clear();
        Assert.False(Store(Alex).HasPassword);
        Assert.True(Store(Kim).HasPassword);

        Store(Alex).ClearAll();
        Assert.False(Store(Kim).HasPassword);
    }

    [Fact]
    public void TheElevatedCopy_UsesTheUserSignedInToTheSession()
    {
        // It may run as another account, whose administrator approved the prompt.
        Assert.Equal(WindowsIdentity.GetCurrent().User, WindowsPasswordStore.ForSignedInUser().User);
        Assert.Equal(WindowsIdentity.GetCurrent().User, WindowsPasswordStore.ForThisUser(_folder).User);
    }
}
