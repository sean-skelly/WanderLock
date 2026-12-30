namespace WanderLock.Services;

/// <summary>
/// The user's password that unlocking signs in with (macOS: the Keychain item, U2). It can't be read back here: only what
/// signs in (<see cref="IUnlockRequester"/>) gets at it. Each system keeps it with its own means.
/// </summary>
public interface IPasswordStore
{
    bool HasPassword { get; }

    /// <summary>Store it, in place of any before. On Windows only an administrator can.</summary>
    void Save(string password);

    /// <summary>Remove it, if there is one. On Windows only an administrator can.</summary>
    void Clear();
}
