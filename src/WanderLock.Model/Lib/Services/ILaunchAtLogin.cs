namespace WanderLock.Services;

/// <summary>
/// Start the app when the user signs in (macOS "Launch at Login").
/// Implemented by RegistryLaunchAtLogin (the per-user Run key).
/// </summary>
public interface ILaunchAtLogin
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}
