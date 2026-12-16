namespace BLEUnlock.Windows.Test;

/// <summary>
/// <see cref="DpapiSecretProtector"/> encrypts secrets (the password, paired devices' keys) for the current Windows user.
/// </summary>
public class DpapiSecretProtectorTests
{
    private static readonly byte[] Irk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");

    [Fact]
    public void Dpapi_RoundTripsForTheCurrentUser()
    {
        var protector = new DpapiSecretProtector();

        var stored = protector.Protect(Irk);

        Assert.NotEqual(Irk, stored);
        Assert.Equal(Irk, protector.Unprotect(stored));
    }
}