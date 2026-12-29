namespace BLEUnlock.Services;

/// <summary>
/// Encrypts the unlock password (<see cref="PasswordStore"/>), so only the current Windows user can read it (DPAPI in
/// the app).
/// </summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] data);

    /// <summary>Throws <see cref="System.Security.Cryptography.CryptographicException"/> if it can't be decrypted.</summary>
    byte[] Unprotect(byte[] data);
}
