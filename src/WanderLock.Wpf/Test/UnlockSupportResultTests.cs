namespace WanderLock.Wpf.Test;

/// <summary>
/// What the elevated copy of the app hands back in its exit code: it writes no log itself (DECISIONS.md 23).
/// </summary>
public class UnlockSupportResultTests
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int InvalidOperation = unchecked((int)0x80131509);
    private const int BadKey = unchecked((int)0x80090003);

    [Fact]
    public void EveryResult_SurvivesTheExitCode()
    {
        foreach (var exit in Enum.GetValues<UnlockSupportExit>())
        {
            foreach (var step in Enum.GetValues<SetupStep>())
            {
                foreach (var error in new[] { 0, SharingViolation, InvalidOperation, BadKey, unchecked((int)0x8007FFFF) })
                {
                    var result = new UnlockSupportResult(exit, step, error);

                    Assert.Equal(result, UnlockSupportResult.FromExitCode(result.ToExitCode()));
                }
            }
        }
    }

    [Theory]
    [InlineData(UnlockSupportExit.Done, 0)]
    [InlineData(UnlockSupportExit.Failed, 1)]
    [InlineData(UnlockSupportExit.Cancelled, 5)]
    public void WithoutAnError_TheExitCodeIsThePlainOne(UnlockSupportExit exit, int expected) =>
        Assert.Equal(expected, new UnlockSupportResult(exit).ToExitCode());

    [Theory]
    [InlineData(unchecked((int)0x80004005))] // neither Windows', .NET's nor a cryptographic one
    [InlineData(32)]
    public void AnotherKindOfNumber_IsLeftOut(int error) =>
        Assert.Equal(new UnlockSupportResult(UnlockSupportExit.Failed, SetupStep.CopyingPlugIn),
            UnlockSupportResult.FromExitCode(new UnlockSupportResult(UnlockSupportExit.Failed, SetupStep.CopyingPlugIn, error).ToExitCode()));

    [Theory]
    [InlineData(-532462766)] // an unhandled .NET exception
    [InlineData(-1073741510)] // ended by Ctrl+C or at sign-out
    [InlineData(6)]
    [InlineData(0x80)]
    [InlineData(0x100)]
    [InlineData(0x04000000)]
    public void AnExitCodeOfAnotherKind_IsUnexpected(int exitCode)
    {
        Assert.Null(UnlockSupportResult.FromExitCode(exitCode));
        Assert.Equal(FormattableString.Invariant($"ended unexpectedly, exit code {exitCode}"), UnlockSupportResult.Describe(exitCode));
    }

    [Theory]
    [InlineData(UnlockSupportExit.Done, SetupStep.None, 0, "done")]
    [InlineData(UnlockSupportExit.Cancelled, SetupStep.None, 0, "canceled")]
    [InlineData(UnlockSupportExit.Failed, SetupStep.None, 0, "failed")]
    [InlineData(UnlockSupportExit.AccessDenied, SetupStep.None, 0, "failed, Windows denied access")]
    [InlineData(UnlockSupportExit.NoPlugIn, SetupStep.ReadingPlugIn, 0, "failed, there was no plug-in to install, while reading the plug-in")]
    [InlineData(UnlockSupportExit.FileProblem, SetupStep.CopyingPlugIn, SharingViolation,
        "failed, a file couldn't be read, written or deleted, while copying the plug-in (system error 32)")]
    [InlineData(UnlockSupportExit.Failed, SetupStep.OpeningPassword, InvalidOperation,
        "failed, while looking up the user's password (.NET error 0x80131509)")]
    [InlineData(UnlockSupportExit.Failed, SetupStep.ChangingPassword, BadKey,
        "failed, while storing or removing the password (system error 0x80090003)")]
    [InlineData(UnlockSupportExit.Done, SetupStep.ChangingPassword, SharingViolation,
        "done, except for storing or removing the password (system error 32)")]
    public void TheLog_SaysHowItWent(UnlockSupportExit exit, SetupStep step, int error, string expected) =>
        Assert.Equal(expected, UnlockSupportResult.Describe(new UnlockSupportResult(exit, step, error).ToExitCode()));

    [Fact]
    public void EachStep_HasItsOwnWords()
    {
        var lines = Enum.GetValues<SetupStep>().Select(s => UnlockSupportResult.Describe(new UnlockSupportResult(UnlockSupportExit.Failed, s).ToExitCode())).ToList();

        Assert.Equal(lines.Count, lines.Distinct().Count());
    }
}