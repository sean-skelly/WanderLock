namespace WanderLock.Services;

/// <summary>
/// Where <see cref="SettingsService"/> keeps the settings, as text; what the text means is the service's business.
/// Implemented by <see cref="SettingsFile"/>.
/// </summary>
public interface ISettingsStore
{
    /// <summary>What was saved last; null if nothing has been saved yet.</summary>
    /// <exception cref="IOException">It can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be read.</exception>
    string? Read();

    /// <summary>
    /// Back up what is saved, because it couldn't be read and the next <see cref="Write"/> replaces it. An earlier backup
    /// is replaced; with nothing saved, there is nothing to back up.
    /// </summary>
    /// <exception cref="IOException">It can't be backed up.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be backed up.</exception>
    void MakeBackup();

    /// <summary>Save this instead of what was saved before.</summary>
    /// <exception cref="IOException">Saving failed.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed.</exception>
    void Write(string json);
}
