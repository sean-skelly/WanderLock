namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// The authentication package the plug-in names in its serialization. An untrusted LSA connection needs no
/// privilege, so the real lookup runs here as it does in LogonUI.
/// </summary>
public class LsaAuthenticationTests
{
    [Fact]
    public void Negotiate_IsFound_AndIsTheSameEachTime()
    {
        var package = LsaAuthentication.NegotiatePackage();

        Assert.Equal(package, LsaAuthentication.NegotiatePackage());
    }
}
