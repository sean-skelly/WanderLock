namespace WanderLock.Windows.Test;

/// <summary>What the log says about a failed sign-in, from the two numbers that Windows gives (NTSTATUS).</summary>
public class SignInErrorTests
{
    [Theory]
    [InlineData(0xC000006D, 0xC000006A, "wrong password (0xC000006D, 0xC000006A)")]
    [InlineData(0xC000006A, 0, "wrong password (0xC000006A)")]
    [InlineData(0xC0000234, 0, "the account is locked (0xC0000234)")]
    [InlineData(0xC000006D, 0xC0000234, "the account is locked (0xC000006D, 0xC0000234)")]
    [InlineData(0xC000006E, 0xC0000071, "the password has expired (0xC000006E, 0xC0000071)")]
    [InlineData(0xC0000224, 0, "the password must be changed (0xC0000224)")]
    [InlineData(0xC000006E, 0xC0000072, "the account is disabled (0xC000006E, 0xC0000072)")]
    [InlineData(0xC0000193, 0, "the account has expired (0xC0000193)")]
    [InlineData(0xC000006E, 0xC000006F, "the account may not sign in at this time (0xC000006E, 0xC000006F)")]
    [InlineData(0xC000006D, 0xC0000064, "no such account (0xC000006D, 0xC0000064)")]
    [InlineData(0xC000005E, 0, "no server could check the password (0xC000005E)")]
    [InlineData(0xC000006D, 0, "wrong user name or password (0xC000006D)")]
    [InlineData(0xC000006E, 0, "an account restriction (0xC000006E)")]
    [InlineData(0xC000006D, 0xC0001234, "wrong user name or password (0xC000006D, 0xC0001234)")]
    [InlineData(0xC0001234, 0, "error 0xC0001234")]
    [InlineData(0xC0001234, 0xC0005678, "error 0xC0001234, 0xC0005678")]
    [InlineData(0, 0, "")]
    public void TheNumbers_GetWords_IfTheyAreCommon(uint status, uint subStatus, string expected) =>
        Assert.Equal(expected, SignInError.Describe(unchecked((int)status), unchecked((int)subStatus)));
}