using System.Runtime.InteropServices;

namespace WanderLock.Windows.Test;

/// <summary>
/// <see cref="WindowsIdleTimeSource"/> reads the keyboard and mouse idle time from Windows.
/// </summary>
public class WindowsIdleTimeSourceTests
{
    private static readonly nint User32 = NativeLibrary.Load("user32.dll");
    private static readonly nint Kernel32 = NativeLibrary.Load("kernel32.dll");

    private static readonly GetLastInputInfo LastInputInfo =
        Marshal.GetDelegateForFunctionPointer<GetLastInputInfo>(NativeLibrary.GetExport(User32, "GetLastInputInfo"));

    private static readonly GetTickCount TickCount =
        Marshal.GetDelegateForFunctionPointer<GetTickCount>(NativeLibrary.GetExport(Kernel32, "GetTickCount"));

    private delegate bool GetLastInputInfo(ref LastInput info);

    private delegate uint GetTickCount();

    [Fact]
    public void IdleTime_IsNonNegative()
    {
        var idle = new WindowsIdleTimeSource().GetIdleTime();

        Assert.True(idle >= TimeSpan.Zero);
    }

    /// <summary>
    /// Windows' clock counts the time the PC slept and .NET's doesn't, so this can only fail on a PC that has slept
    /// since it was started.
    /// </summary>
    [Fact]
    public void IdleTime_IsMeasuredWithWindowsClock_WhichCountsSleep() // LOCK-8
    {
        var source = new WindowsIdleTimeSource();
        uint lastInput, earliest, latest;
        TimeSpan idle;
        do // again if the keyboard or mouse was used meanwhile
        {
            lastInput = ReadLastInput();
            earliest = TickCount() - lastInput;
            idle = source.GetIdleTime();
            latest = TickCount() - lastInput;
        }
        while (ReadLastInput() != lastInput);

        Assert.InRange(idle, TimeSpan.FromMilliseconds(earliest), TimeSpan.FromMilliseconds(latest));
    }

    private static uint ReadLastInput()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        Assert.True(LastInputInfo(ref info));
        return info.Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Time;
    }
}
