using System.Runtime.InteropServices;

namespace WanderLock.Windows;

/// <summary>
/// Keyboard/mouse idle time from <c>GetLastInputInfo</c>.
/// </summary>
public sealed partial class WindowsIdleTimeSource : IIdleTimeSource
{
    public TimeSpan GetIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
            return TimeSpan.Zero; // unknown: treat as active, the safe choice for "prevent locking while in use"

        // Both values are 32-bit tick counts; unsigned subtraction handles wrap-around.
        var idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LASTINPUTINFO info);
}
