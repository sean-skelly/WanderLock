using System.Runtime.InteropServices;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// The authentication package a serialization names: "Negotiate", looked up through LSA as Microsoft's
/// credential provider sample does (<c>RetrieveNegotiateAuthPackage</c>).
/// </summary>
internal static partial class LsaAuthentication
{
    public static uint NegotiatePackage()
    {
        var status = LsaConnectUntrusted(out var handle);
        if (status != 0)
            throw new InvalidOperationException($"LsaConnectUntrusted failed: 0x{status:X8}");
        try
        {
            var name = "Negotiate"u8.ToArray();
            unsafe
            {
                fixed (byte* buffer = name)
                {
                    var packageName = new LsaString { Length = (ushort)name.Length, MaximumLength = (ushort)name.Length, Buffer = (nint)buffer };
                    status = LsaLookupAuthenticationPackage(handle, ref packageName, out var package);
                    if (status != 0)
                        throw new InvalidOperationException($"LsaLookupAuthenticationPackage failed: 0x{status:X8}");
                    return package;
                }
            }
        }
        finally
        {
            // Ignored on purpose: the package is already known, and throwing from here would hide the result (or
            // the real exception). A failure costs one LSA handle, freed when LogonUI exits.
            _ = LsaDeregisterLogonProcess(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaString
    {
        public ushort Length;
        public ushort MaximumLength;
        public nint Buffer;
    }

    // Loaded from System32 only: this runs as SYSTEM on the lock screen, so no other folder may supply the DLL.
    [LibraryImport("secur32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int LsaConnectUntrusted(out nint handle);

    [LibraryImport("secur32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int LsaLookupAuthenticationPackage(nint handle, ref LsaString packageName, out uint package);

    [LibraryImport("secur32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int LsaDeregisterLogonProcess(nint handle);
}
