using System.Diagnostics;
using BLEUnlock.Windows.CredentialProvider;

namespace BLEUnlock.Windows;

/// <summary>
/// The sign-in plug-in's own version, which follows SemVer and not the app's version (PLAN §6 decision 19). So an updated
/// app rarely needs a new plug-in: a major version is a breaking change, a minor one adds something, a patch only fixes.
/// </summary>
public static class PlugInVersion
{
    /// <summary>
    /// The version this app needs, major and minor. Raise it to the plug-in's (<c>Version</c> in
    /// BLEUnlock.Windows.CredentialProvider.csproj) after a breaking change, or when the app can't do without what a minor
    /// version added; not for a fix, or for something the app can do without.
    /// </summary>
    public static Version Required { get; } = new(1, 0);

    /// <summary>The version of the plug-in this app was built with, and carries once it is published.</summary>
    public static Version Carried => ThreeParts(typeof(Exports).Assembly.GetName().Version!);

    /// <summary>The version stamped in a plug-in's file; 0.0.0 if there is none.</summary>
    public static Version Of(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }

    /// <summary>Whether an app that needs one version works with an installed plug-in: the same major version, and at least
    /// that minor one.</summary>
    public static bool Works(Version installed, Version required)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(required);
        return installed.Major == required.Major && installed.Minor >= required.Minor;
    }

    private static Version ThreeParts(Version version) => new(version.Major, version.Minor, version.Build);
}
