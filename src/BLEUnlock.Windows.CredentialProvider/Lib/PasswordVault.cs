using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace BLEUnlock.Windows.CredentialProvider;

/// <summary>
/// The Windows passwords that unlocking signs in with, one file per user (PLAN §6 decision 18). What protects them is who
/// may open the files: only SYSTEM, as which the plug-in runs, and administrators. A program running as the user can see
/// that there is one, but can't read it, and so can't use it to become administrator. An elevated copy of the app writes
/// them.
/// </summary>
/// <remarks>
/// They are also encrypted for this PC (<see cref="MachineSecret"/>), so that a file in a backup is no use elsewhere. That
/// is no protection from programs on this PC: any of them could decrypt what it can read.
/// </remarks>
internal sealed class PasswordVault
{
    /// <summary>The longest password Windows allows, in UTF-16 code units.</summary>
    public const int MaxPasswordLength = 256;

    private readonly SecurityIdentifier? _extraAccess;

    /// <param name="owner">The files' owner: Administrators. An owner may always change who has access, so it must not be the
    /// user. Null keeps the default, for tests, which can't set another.</param>
    /// <param name="extraAccess">Tests only: someone else who may read the files.</param>
    public PasswordVault(string folder, SecurityIdentifier? owner, SecurityIdentifier? extraAccess = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        Folder = folder;
        Owner = owner;
        _extraAccess = extraAccess;
    }

    /// <summary>The plug-in's folder, <c>Program Files\BLEUnlockWin</c>, where only administrators can make files.</summary>
    public static string PlugInFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BLEUnlockWin");

    /// <summary>Where the files are. Its name, like theirs, doesn't say what they hold.</summary>
    public static string DefaultFolder { get; } = Path.Combine(PlugInFolder, "data");

    /// <summary>The real one.</summary>
    public static PasswordVault ForThisComputer() => new(DefaultFolder, Administrators);

    /// <summary>The files' owner on a real PC.</summary>
    public static SecurityIdentifier Administrators { get; } = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    public string Folder { get; }

    public SecurityIdentifier? Owner { get; }

    private string FileOf(SecurityIdentifier user) => Path.Combine(Folder, user.Value + ".bin");

    /// <summary>Whether a password is stored for the user. Anyone may ask.</summary>
    public bool Has(SecurityIdentifier user) => File.Exists(FileOf(user));

    /// <summary>The password, which the caller wipes; null if there is none, or it can't be read or decrypted.</summary>
    public char[]? Read(SecurityIdentifier user)
    {
        byte[]? plain = null;
        try
        {
            plain = MachineSecret.Unprotect(File.ReadAllBytes(FileOf(user)));
            var password = MemoryMarshal.Cast<byte, char>(plain).ToArray();
            return password.Length > 0 ? password : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Store the user's password, in place of any before. Needs administrator rights in the real folder.</summary>
    public void Save(SecurityIdentifier user, ReadOnlySpan<char> password)
    {
        if (password.IsEmpty)
            throw new ArgumentException("The password is empty.", nameof(password));
        if (password.Length > MaxPasswordLength)
            throw new ArgumentOutOfRangeException(nameof(password), "The password is too long.");

        var data = MachineSecret.Protect(MemoryMarshal.AsBytes(password));
        Directory.CreateDirectory(Folder);
        // Made anew, with its access rules from the first moment: a file that was there would keep its own.
        Clear(user);
        using var file = new FileInfo(FileOf(user)).Create(FileMode.CreateNew, FileSystemRights.WriteData, FileShare.None,
            bufferSize: 4096, FileOptions.None, CreateSecurity());
        file.Write(data);
    }

    public void Clear(SecurityIdentifier user)
    {
        if (Has(user))
            File.Delete(FileOf(user));
    }

    /// <summary>Remove every user's password, with the folder.</summary>
    public void ClearAll()
    {
        if (Directory.Exists(Folder))
            Directory.Delete(Folder, recursive: true);
    }

    private FileSecurity CreateSecurity()
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
        Allow(Administrators, FileSystemRights.FullControl);
        if (_extraAccess is not null)
            Allow(_extraAccess, FileSystemRights.Modify);
        if (Owner is not null)
            security.SetOwner(Owner);
        return security;

        void Allow(SecurityIdentifier who, FileSystemRights rights) =>
            security.AddAccessRule(new FileSystemAccessRule(who, rights, AccessControlType.Allow));
    }
}
