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
}
