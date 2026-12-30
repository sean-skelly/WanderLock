using System.Security.Principal;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// Who is signed in to the session, asked of Windows as the plug-in does. The tests run in a signed-in session, as the
/// lock screen of a locked PC does.
/// </summary>
public class SignedInUserTests
{
    [Fact]
    public void OfThisSession_IsTheUserRunningTheTests()
    {
        using var current = WindowsIdentity.GetCurrent();

        Assert.Equal(current.User, SignedInUser.OfThisSession());
    }

    [Fact]
    public void OfASessionWithoutAUser_IsNobody()
    {
        Assert.Null(SignedInUser.Of(0)); // the services' session: nobody signs in to it
    }

    [Fact]
    public void OfASessionThatDoesNotExist_IsNobody()
    {
        Assert.Null(SignedInUser.Of(int.MaxValue));
    }
}
