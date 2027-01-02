namespace WanderLock.Wpf;

/// <summary>
/// How the elevated copy of the app ended, packed into its exit code, the only thing it hands back: how it went, the step
/// that failed and the error's number, but no message, which could hold private details.
/// </summary>
/// <param name="Exit">How it went.</param>
/// <param name="Step">Where it failed. With <see cref="UnlockSupportExit.Done"/>, the one part that failed.</param>
/// <param name="Error">The error's <see cref="Exception.HResult"/>; 0 if there is none, or it is of a kind that isn't handed back.</param>
public readonly record struct UnlockSupportResult(UnlockSupportExit Exit, SetupStep Step = SetupStep.None, int Error = 0)
{
    // The exit code, from the lowest bit: 4 bits for Exit, 4 for Step, 16 for the error's number and 2 for its kind. The
    // rest is 0, which tells it from the codes that Windows gives a program that crashed or was ended.
    private const int StepShift = 4;
    private const int NumberShift = 8;
    private const int KindShift = 24;
    private const int UsedBits = 26;

    private const int SystemKind = 1;
    private const int DotNetKind = 2;

    /// <summary>The upper half of an error's HRESULT, by its kind in the exit code: Windows, .NET, cryptography.</summary>
    private static readonly int[] Kinds = [0, 0x8007, 0x8013, 0x8009];

    public int ToExitCode()
    {
        var kind = Math.Max(0, Array.IndexOf(Kinds, (Error >> 16) & 0xFFFF));
        var number = kind == 0 ? 0 : Error & 0xFFFF;
        return (int)Exit | ((int)Step << StepShift) | (number << NumberShift) | (kind << KindShift);
    }

    /// <summary>Read an exit code; null if the copy didn't end by itself, for example because it crashed.</summary>
    public static UnlockSupportResult? FromExitCode(int exitCode)
    {
        var exit = (UnlockSupportExit)(exitCode & 0xF);
        var step = (SetupStep)((exitCode >> StepShift) & 0xF);
        var number = (exitCode >> NumberShift) & 0xFFFF;
        var kind = (exitCode >> KindShift) & 0x3;
        if (exitCode >> UsedBits != 0 || !Enum.IsDefined(exit) || !Enum.IsDefined(step) || (kind == 0 && number != 0))
            return null;
        return new UnlockSupportResult(exit, step, kind == 0 ? 0 : (Kinds[kind] << 16) | number);
    }

    /// <summary>What an exit code of the elevated copy means, for the log.</summary>
    public static string Describe(int exitCode) => FromExitCode(exitCode) is { } result
        ? $"{Describe(result.Exit)}{DescribeStep(result)}{DescribeError(result.Error)}"
        : FormattableString.Invariant($"ended unexpectedly, exit code {exitCode}");

    private static string Describe(UnlockSupportExit exit) => exit switch
    {
        UnlockSupportExit.Done => "done",
        UnlockSupportExit.Failed => "failed",
        UnlockSupportExit.NoPlugIn => "failed, there was no plug-in to install",
        UnlockSupportExit.AccessDenied => "failed, Windows denied access",
        UnlockSupportExit.FileProblem => "failed, a file couldn't be read, written or deleted",
        UnlockSupportExit.Cancelled => "canceled",
        _ => exit.ToString(),
    };

    private static string DescribeStep(UnlockSupportResult result)
    {
        var step = result.Step switch
        {
            SetupStep.None => "",
            SetupStep.ReadingPlugIn => "reading the plug-in",
            SetupStep.CopyingPlugIn => "copying the plug-in",
            SetupStep.RegisteringPlugIn => "registering the plug-in",
            SetupStep.UnregisteringPlugIn => "unregistering the plug-in",
            SetupStep.OpeningPassword => "looking up the user's password",
            SetupStep.ChangingPassword => "storing or removing the password",
            SetupStep.DeletingPasswords => "deleting the stored passwords",
            _ => result.Step.ToString(),
        };
        if (step.Length == 0)
            return "";
        return result.Exit == UnlockSupportExit.Done ? $", except for {step}" : $", while {step}";
    }

    private static string DescribeError(int error)
    {
        if (error == 0)
            return "";
        var kind = (error >> 16) & 0xFFFF;
        if (kind == Kinds[SystemKind])
            return FormattableString.Invariant($" (system error {error & 0xFFFF})"); // as Windows' own lists number it
        return FormattableString.Invariant($" ({(kind == Kinds[DotNetKind] ? ".NET" : "system")} error 0x{error:X8})");
    }
}

/// <summary>What became of the password dialog.</summary>
/// <param name="IsDone">The password was stored or removed.</param>
/// <param name="Failure">Otherwise: why that failed, or null if the user just closed the dialog.</param>
public readonly record struct PasswordAnswer(bool IsDone, Exception? Failure = null);