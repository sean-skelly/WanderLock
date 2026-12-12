namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Encrypts secrets kept in the settings file (paired-device keys; later the unlock password), so only the
/// current Windows user can read them (DPAPI in the app).
/// </summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] data);

    /// <summary>Throws <see cref="System.Security.Cryptography.CryptographicException"/> if it can't be decrypted.</summary>
    byte[] Unprotect(byte[] data);
}
