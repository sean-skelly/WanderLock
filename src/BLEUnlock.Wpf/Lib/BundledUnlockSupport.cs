using System.IO;

namespace BLEUnlock.Wpf;

/// <summary>
/// The sign-in plug-in's native DLL carried inside the single exe (PLAN §6 decision 13). A publish for a
/// runtime (<c>dotnet publish src/BLEUnlock.Wpf/Lib -r win-x64</c>) builds it with Native AOT and embeds it under
/// <see cref="ResourceName"/> (BLEUnlock.Wpf.csproj); a normal build has none.
/// </summary>
public static class BundledUnlockSupport
{
    public const string ResourceName = "BLEUnlockWin.CredentialProvider.native.dll";

    /// <summary>The embedded plug-in, or null if this build doesn't carry one.</summary>
    public static Stream? Open() => typeof(BundledUnlockSupport).Assembly.GetManifestResourceStream(ResourceName);

    /// <summary>
    /// The plug-in Install Unlock Support… would install: the embedded one, or else the native DLL at
    /// <paramref name="developmentSource"/> (a development build's <c>native\</c> folder), if it is there; null if neither.
    /// </summary>
    /// <param name="developmentSource">Only in a development build (<see cref="UnlockSupportInstaller.DefaultSource"/>).</param>
    public static Stream? OpenCarried(string? developmentSource) =>
        Open() ?? (developmentSource is not null && File.Exists(developmentSource) ? File.OpenRead(developmentSource) : null);
}
