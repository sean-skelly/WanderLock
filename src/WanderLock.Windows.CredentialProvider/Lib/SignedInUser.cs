using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace WanderLock.Windows.CredentialProvider;

/// <summary>
/// Who is signed in to a Windows session. The lock screen of a locked PC runs in the session of the user who locked it;
/// at the sign-in after a restart, nobody is signed in to its session yet.
/// </summary>
internal static partial class SignedInUser
{
    /// <summary>The user signed in to the session this process (LogonUI) runs in, or null for nobody.</summary>
    public static SecurityIdentifier? OfThisSession()
    {
        using var process = Process.GetCurrentProcess();
        return Of(process.SessionId);
    }

    /// <summary>The user signed in to <paramref name="session"/>, or null for nobody.</summary>
    /// <exception cref="IdentityNotMappedException">Someone is, but Windows can't say which account that is.</exception>
    public static SecurityIdentifier? Of(int session)
    {
        var name = Query(session, WtsUserName);
        return name.Length == 0 ? null
            : (SecurityIdentifier)new NTAccount(Query(session, WtsDomainName), name).Translate(typeof(SecurityIdentifier));
    }

    /// <returns>Empty if there is no such session, or nobody is signed in to it.</returns>
    private static string Query(int session, int infoClass)
    {
        if (!WTSQuerySessionInformationW(0, session, infoClass, out var buffer, out _))
            return "";
        try
        {
            return Marshal.PtrToStringUni(buffer) ?? "";
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    // WTS_INFO_CLASS
    private const int WtsUserName = 5;
    private const int WtsDomainName = 7;

    // Loaded from System32 only: this runs as SYSTEM on the lock screen, so no other folder may supply the DLL.
    [LibraryImport("wtsapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(nint server, int session, int infoClass, out nint buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void WTSFreeMemory(nint memory);
}
