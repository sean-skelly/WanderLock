using System.Reflection;

namespace WanderLock.Wpf;

/// <summary>What kind of build this is, and its version.</summary>
public static class BuildInfo
{
    /// <summary>The full version given to the build, such as "0.1.0" or "0.1.0-beta.2", for the About window, the log and update checks.</summary>
    public static string Version { get; } = WithoutCommit(
        typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "");

    /// <summary>The version in <paramref name="productVersion"/>, which ends with "+" and the commit it was built from.</summary>
    public static string WithoutCommit(string productVersion)
    {
        ArgumentNullException.ThrowIfNull(productVersion);
        return productVersion.Split('+')[0] is { Length: > 0 } version ? version : "0.0.0";
    }

    /// <summary>
    /// A Debug build, as used for development and the VM test; releases are published in Release
    /// (docs/RELEASING.md). Test-only shortcuts such as <c>--simulate --live</c> work only here.
    /// </summary>
#if DEBUG
    public const bool IsDevelopmentBuild = true;
#else
    public const bool IsDevelopmentBuild = false;
#endif
}
