namespace BLEUnlock.Wpf;

/// <summary>What kind of build this is, and its version.</summary>
public static class BuildInfo
{
    /// <summary>"major.minor.patch" from this app's assembly version, for the About window and update checks.</summary>
    public static string Version { get; } =
        typeof(BuildInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>
    /// A Debug build, as used for development and the VM test; releases are published in Release
    /// (README "Release Build"). Test-only shortcuts such as <c>--simulate --live</c> work only here.
    /// </summary>
#if DEBUG
    public const bool IsDevelopmentBuild = true;
#else
    public const bool IsDevelopmentBuild = false;
#endif
}
