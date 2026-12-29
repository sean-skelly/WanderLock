using System.Security.Principal;
using BLEUnlock.Windows.CredentialProvider;

namespace BLEUnlock.Windows;

/// <summary>
/// One user's Windows password, which the sign-in plug-in keeps (<see cref="PasswordVault"/>, PLAN §6 decision 18). The app
/// can see whether there is one; storing and removing it takes an elevated copy of the app
/// (<c>--set-password</c>).
/// </summary>
public sealed class WindowsPasswordStore : IPasswordStore
{
    private readonly PasswordVault _vault;

    /// <param name="owner">Who owns the files; null keeps the default, for tests (see <see cref="PasswordVault"/>).</param>
    /// <param name="extraAccess">Tests only: someone else who may read the files.</param>
    public WindowsPasswordStore(string folder, SecurityIdentifier user, SecurityIdentifier? owner, SecurityIdentifier? extraAccess = null)
    {
        _vault = new PasswordVault(folder, owner, extraAccess);
        User = user ?? throw new ArgumentNullException(nameof(user));
    }

    /// <summary>For the app: the user it runs as.</summary>
    public static WindowsPasswordStore ForThisUser(string folder)
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPasswordStore(folder, identity.User!, PasswordVault.Administrators);
    }

    /// <summary>
    /// For the elevated copy: the user signed in to this Windows session. The copy itself may run as another account, whose
    /// administrator approved the prompt. Windows says who it is, not the command line, which any program can write.
    /// </summary>
    /// <exception cref="InvalidOperationException">Nobody is signed in to the session.</exception>
    public static WindowsPasswordStore ForSignedInUser() =>
        new(PasswordVault.DefaultFolder,
            SignedInUser.OfThisSession() ?? throw new InvalidOperationException("Nobody is signed in to this Windows session."),
            PasswordVault.Administrators);

    public SecurityIdentifier User { get; }

    public bool HasPassword => _vault.Has(User);

    public void Save(string password) => _vault.Save(User, password);

    public void Clear() => _vault.Clear(User);

    /// <summary>Remove every user's password: the plug-in is going, and nothing else can use them.</summary>
    public void ClearAll() => _vault.ClearAll();
}
