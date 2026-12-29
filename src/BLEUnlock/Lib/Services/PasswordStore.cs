using System.Security.Cryptography;
using System.Text;

namespace BLEUnlock.Services;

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
    private readonly ILog _log;
    private bool _problemLogged; // until it can be read again: a locked PC asks for it every second

    /// <param name="log">Told when a password is stored or removed, or can't be; never the password.</param>
    public PasswordStore(string path, ISecretProtector protector, ILog log)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = path;
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary><c>%APPDATA%\BLEUnlockWin\password.bin</c>, beside the settings.</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "password.bin");

    public bool HasPassword => File.Exists(_path);

    public string? Read()
    {
        if (!HasPassword)
            return null;
        try
        {
            var password = Encoding.UTF8.GetString(_protector.Unprotect(File.ReadAllBytes(_path)));
            _problemLogged = false;
            return password;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            if (!_problemLogged)
                _log.Problem("The stored password can't be read", ex);
            _problemLogged = true;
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
            _log.Info($"A password was stored");
        }
        catch (Exception ex)
        {
            _log.Problem("Storing the password failed", ex);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void Clear()
    {
        if (!HasPassword)
            return;
        try
        {
            File.Delete(_path);
            _log.Info($"The stored password was removed");
        }
        catch (Exception ex)
        {
            _log.Problem("Removing the stored password failed", ex);
            throw;
        }
    }
}
