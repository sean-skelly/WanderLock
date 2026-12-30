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
    /// Keep a copy of what is saved, because it couldn't be read and the next <see cref="Write"/> replaces it. A copy kept
    /// earlier is replaced; with nothing saved, there is nothing to keep.
    /// </summary>
    /// <exception cref="IOException">It can't be copied.</exception>
    /// <exception cref="UnauthorizedAccessException">It can't be copied.</exception>
    void KeepCopy();

    /// <summary>Save this instead of what was saved before.</summary>
    /// <exception cref="IOException">Saving failed.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed.</exception>
    void Write(string json);
}
