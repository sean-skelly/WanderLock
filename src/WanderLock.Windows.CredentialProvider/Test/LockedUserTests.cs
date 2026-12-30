namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>The locked session's user, from what LogonUI tells the provider.</summary>
public class LockedUserTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    [Theory]
    [InlineData(@"PC\alex", "PC", "alex")]
    [InlineData(@"MicrosoftAccount\alex@example.com", "MicrosoftAccount", "alex@example.com")]
    [InlineData("alex", "THISPC", "alex")]
    [InlineData(@".\alex", "THISPC", "alex")]
    public void FromQualifiedName_GivesDomainAndName(string qualified, string domain, string name)
    {
        Assert.Equal(new LockedUser(Sid, domain, name), LockedUser.FromQualifiedName(Sid, qualified, "THISPC"));
    }

    [Fact]
    public void FromQualifiedName_RejectsMissingValues()
    {
        Assert.ThrowsAny<ArgumentException>(() => LockedUser.FromQualifiedName("", @"PC\alex", "THISPC"));
        Assert.ThrowsAny<ArgumentException>(() => LockedUser.FromQualifiedName(Sid, "", "THISPC"));
    }
}
