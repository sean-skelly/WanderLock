using System.IO;

namespace BLEUnlockWin.Platform;

/// <summary>
/// The sign-in plug-in's native DLL carried inside the single exe (PLAN §6 decision 13). A publish for a
/// runtime (<c>dotnet publish src/BLEUnlockWin -r win-x64</c>) builds it with Native AOT and embeds it under
/// <see cref="ResourceName"/> (BLEUnlockWin.csproj); a normal build has none.
/// </summary>
public static class BundledUnlockSupport
{
    public const string ResourceName = "BLEUnlockWin.CredentialProvider.native.dll";

    /// <summary>The embedded plug-in, or null if this build doesn't carry one.</summary>
    public static Stream? Open() => typeof(BundledUnlockSupport).Assembly.GetManifestResourceStream(ResourceName);
}
