using System.Text;

namespace WanderLock.Windows.CredentialProvider.Test;

/// <summary>
/// KERB_INTERACTIVE_UNLOCK_LOGON packed the way LogonUI expects (Microsoft's credential provider sample,
/// KerbInteractiveUnlockLogonPack): the 64-byte x64 header, then domain, user name and password as UTF-16
/// without terminators, each UNICODE_STRING's Buffer holding its offset from the start.
/// </summary>
public class KerbUnlockLogonTests
{
    [Fact]
    public void Pack_LaysOutTheHeaderAndStrings()
    {
        var packed = KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "PC", "alex", "pw!");

        Assert.Equal(64 + 2 * (2 + 4 + 3), packed.Length);
        Assert.Equal(7, BitConverter.ToInt32(packed, 0));
        AssertString(packed, 8, "PC", expectedOffset: 64);
        AssertString(packed, 24, "alex", expectedOffset: 64 + 4);
        AssertString(packed, 40, "pw!", expectedOffset: 64 + 4 + 8);
        Assert.Equal(0L, BitConverter.ToInt64(packed, 56)); // LogonId
    }

    private static void AssertString(byte[] packed, int at, string expected, int expectedOffset)
    {
        var length = BitConverter.ToUInt16(packed, at);
        Assert.Equal(expected.Length * 2, length);
        Assert.Equal(length, BitConverter.ToUInt16(packed, at + 2)); // MaximumLength
        Assert.Equal(expectedOffset, BitConverter.ToInt64(packed, at + 8));
        Assert.Equal(expected, Encoding.Unicode.GetString(packed, expectedOffset, length));
    }

    [Fact]
    public void Pack_ForALogon_DiffersOnlyInTheMessageType()
    {
        var unlock = KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "PC", "alex", "pw!");
        var logon = KerbUnlockLogon.Pack(KerbLogonType.InteractiveLogon, "PC", "alex", "pw!");

        Assert.Equal(2, BitConverter.ToInt32(logon, 0)); // KerbInteractiveLogon
        Assert.Equal(unlock[4..], logon[4..]);
    }

    [Fact]
    public void Pack_AllowsAnEmptyDomain()
    {
        var packed = KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "", "alex", "pw");

        Assert.Equal(0, BitConverter.ToUInt16(packed, 8));
        Assert.Equal(64L, BitConverter.ToInt64(packed, 32)); // the user name starts right after the header
    }

    [Fact]
    public void Pack_RejectsMissingUserOrPassword()
    {
        Assert.ThrowsAny<ArgumentException>(() => KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "PC", "", "pw"));
        Assert.ThrowsAny<ArgumentException>(() => KerbUnlockLogon.Pack(KerbLogonType.WorkstationUnlock, "PC", "alex", ""));
    }
}
