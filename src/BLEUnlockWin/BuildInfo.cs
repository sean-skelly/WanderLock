namespace BLEUnlockWin;

/// <summary>What kind of build this is.</summary>
public static class BuildInfo
{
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
