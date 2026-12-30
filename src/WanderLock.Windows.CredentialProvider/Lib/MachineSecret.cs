using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// Windows' own encryption (DPAPI) for this PC: nothing can decrypt the data on another one, but any program on this one
/// can. Called directly, since the plug-in uses no packages.
/// </summary>
internal static unsafe partial class MachineSecret
{
    private const uint NoPrompt = 0x1; // CRYPTPROTECT_UI_FORBIDDEN
    private const uint ForThisPC = 0x4; // CRYPTPROTECT_LOCAL_MACHINE

    /// <exception cref="CryptographicException">Windows couldn't encrypt it.</exception>
    public static byte[] Protect(ReadOnlySpan<byte> data)
    {
        fixed (byte* bytes = data)
        {
            var input = new Blob { Length = (uint)data.Length, Data = bytes };
            return Take(CryptProtectData(&input, null, null, 0, 0, NoPrompt | ForThisPC, out var output), output);
        }
    }

    /// <summary>The caller wipes the result.</summary>
    /// <exception cref="CryptographicException">The data is damaged, or from another PC.</exception>
    public static byte[] Unprotect(ReadOnlySpan<byte> data)
    {
        fixed (byte* bytes = data)
        {
            var input = new Blob { Length = (uint)data.Length, Data = bytes };
            return Take(CryptUnprotectData(&input, null, null, 0, 0, NoPrompt, out var output), output);
        }
    }

    /// <summary>Copy what Windows returned, then wipe and free it.</summary>
    private static byte[] Take(bool succeeded, Blob output)
    {
        if (!succeeded)
            throw new CryptographicException(Marshal.GetLastPInvokeError());
        var result = new Span<byte>(output.Data, (int)output.Length);
        try
        {
            return result.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(result);
            LocalFree((nint)output.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public uint Length;
        public byte* Data;
    }

    // Loaded from System32 only: this runs as SYSTEM on the lock screen, so no other folder may supply the DLL.
    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(Blob* input, char* description, Blob* entropy, nint reserved, nint prompt,
        uint flags, out Blob output);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(Blob* input, char** description, Blob* entropy, nint reserved, nint prompt,
        uint flags, out Blob output);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint LocalFree(nint memory);
}
