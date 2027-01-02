namespace WanderLock.Windows;

/// <summary>The two numbers that Windows gives for a failed sign-in, in words for the log.</summary>
public static class SignInError
{
    /// <summary>What they mean, if it is one of the common ones, and the numbers; empty if there are none.</summary>
    /// <param name="status">The NTSTATUS, often only "logon failure".</param>
    /// <param name="subStatus">The reason in more detail, or 0.</param>
    public static string Describe(int status, int subStatus)
    {
        if (status == 0)
            return "";
        var numbers = subStatus == 0
            ? FormattableString.Invariant($"0x{status:X8}")
            : FormattableString.Invariant($"0x{status:X8}, 0x{subStatus:X8}");
        return (WordsFor(subStatus) ?? WordsFor(status)) is { } words ? $"{words} ({numbers})" : $"error {numbers}";
    }

    private static string? WordsFor(int status) => unchecked((uint)status) switch
    {
        0xC000005E => "no server could check the password", // STATUS_NO_LOGON_SERVERS
        0xC0000064 => "no such account", // STATUS_NO_SUCH_USER
        0xC000006A => "wrong password", // STATUS_WRONG_PASSWORD
        0xC000006D => "wrong user name or password", // STATUS_LOGON_FAILURE
        0xC000006E => "an account restriction", // STATUS_ACCOUNT_RESTRICTION
        0xC000006F => "the account may not sign in at this time", // STATUS_INVALID_LOGON_HOURS
        0xC0000071 => "the password has expired", // STATUS_PASSWORD_EXPIRED
        0xC0000072 => "the account is disabled", // STATUS_ACCOUNT_DISABLED
        0xC0000193 => "the account has expired", // STATUS_ACCOUNT_EXPIRED
        0xC0000224 => "the password must be changed", // STATUS_PASSWORD_MUST_CHANGE
        0xC0000234 => "the account is locked", // STATUS_ACCOUNT_LOCKED_OUT
        _ => null,
    };
}