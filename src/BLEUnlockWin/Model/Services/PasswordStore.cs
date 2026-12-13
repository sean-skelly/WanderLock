using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace BLEUnlockWin.Model.Services;

/// <summary>The Windows password that unlocking signs in with (macOS: the Keychain item, U2).</summary>
public interface IPasswordStore
{
    bool HasPassword { get; }

    /// <summary>The password, or null if none is stored or it can't be decrypted.</summary>
    string? Read();

    void Save(string password);

    void Clear();
}

/// <summary>
/// Keeps the password in one file, encrypted for the user's Windows account (<see cref="ISecretProtector"/>,
/// DPAPI in the app): only this account on this PC can read it back, as the macOS Keychain item is
/// "when unlocked, this device only".
/// </summary>
public sealed class PasswordStore : IPasswordStore
{
    private readonly string _path;
    private readonly ISecretProtector _protector;

    public PasswordStore(string path, ISecretProtector protector)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = path;
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
    }

    /// <summary><c>%APPDATA%\BLEUnlockWin\password.bin</c>, beside the settings.</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "password.bin");

    public bool HasPassword => File.Exists(_path);

    public string? Read()
    {
        try
        {
            return Encoding.UTF8.GetString(_protector.Unprotect(File.ReadAllBytes(_path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    public void Save(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var plain = Encoding.UTF8.GetBytes(password);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.WriteAllBytes(_path, _protector.Protect(plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void Clear()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
