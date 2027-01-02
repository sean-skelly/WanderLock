using System.Globalization;

namespace WanderLock.Test.Services;

/// <summary>
/// What must not reach a log file, because people attach logs to public issues: paths that name the user, the
/// names and IDs of the account and the computer, and Bluetooth addresses.
/// </summary>
public class RedactingLogTests
{
    private readonly Mock<ILog> _inner = new();

    private string Written(string message, string userFolder = @"C:\Users\Alex Doe", string account = "", string computer = "")
    {
        new RedactingLog(_inner.Object, userFolder, account, computer).Write(LogDetail.Normal, message);
        return (string)_inner.Invocations.Single().Arguments[1]!;
    }

    [Theory]
    [InlineData(@"Access to 'C:\Users\Alex Doe\AppData\x.json' is denied.", @"Access to '~\AppData\x.json' is denied.")]
    [InlineData(@"c:\users\alex doe is gone", "~ is gone")]
    [InlineData("Access to 'C:/Users/Alex Doe/AppData/x.json' is denied.", "Access to '~/AppData/x.json' is denied.")]
    [InlineData("in C:/Dev Folder/src/Engine.cs:line 12", "in …/Engine.cs:line 12")]
    [InlineData(@"in C:\Dev Folder/src\Engine.cs", @"in …\Engine.cs")]
    [InlineData("open file:///C:/Users/someone/x.txt", "open file:///…/x.txt")]
    [InlineData(@"in C:\Dev Folder\src\Engine.cs:line 12", @"in …\Engine.cs:line 12")]
    [InlineData(@"from D:\a\b.txt to E:\c\d.txt", @"from …\b.txt to …\d.txt")]
    [InlineData("in /home/alex/src/Engine.cs:line 12", "in …/Engine.cs:line 12")]
    [InlineData("see https://example.com/a/b and/or c", "see https://example.com/a/b and/or c")]
    public void Paths_LoseWhatNamesTheUserOrThePc(string message, string expected) =>
        Assert.Equal(expected, Written(message));

    [Fact]
    public void AMacOrLinuxHomeFolder_IsReplacedToo() =>
        Assert.Equal("open ~/Library/Logs/x.log", Written("open /Users/alex/Library/Logs/x.log", "/Users/alex"));

    [Fact]
    public void AnotherFolderThatStartsTheSame_IsNotTakenForTheUsers() =>
        Assert.DoesNotContain("~", Written(@"C:\Users\Alex Doe2\x.txt"));

    [Fact]
    public void WithoutAUserFolder_TheRestStillWorks() =>
        Assert.Equal(@"…\x.txt", Written(@"C:\Users\alex\x.txt", userFolder: ""));

    [Theory]
    [InlineData("00:11:22:33:44:55")]
    [InlineData("5a-11-22-33-44-01")]
    public void BluetoothAddresses_AreLeftOut(string address) =>
        Assert.Equal("reading <address> failed", Written($"reading {address} failed"));

    [Theory]
    [InlineData(@"Access to '\\server\home\alex\x.json' is denied.", @"Access to '…\x.json' is denied.")]
    [InlineData(@"open \\server\home/Alex Doe/x.json", "open …/x.json")]
    [InlineData(@"open \\?\UNC\server\home\alex\x.json", @"open …\x.json")]
    [InlineData(@"open \\?\C:\Dev\x.json", @"open \\?\…\x.json")]
    [InlineData("open file://server/home/alex/x.json", "open file:…/x.json")]
    public void NetworkFolders_LoseTheServerAndTheUser(string message, string expected) =>
        Assert.Equal(expected, Written(message));

    [Fact]
    public void AUserFolderOnAServer_IsReplacedToo() =>
        Assert.Equal(@"open ~\x.json", Written(@"open \\server\home\alex\x.json", @"\\server\home\alex"));

    [Theory]
    [InlineData("BluetoothLE#BluetoothLE00:11:22:33:44:55-5a:11:22:33:44:01", "BluetoothLE#BluetoothLE<address>")]
    [InlineData("Bluetooth#Bluetooth00:11:22:33:44:55-5a:11:22:33:44:01 failed", "Bluetooth#Bluetooth<address> failed")]
    [InlineData(@"BTHLE\DEV_001122334455\8&1", @"BTHLE\DEV_<address>\8&1")]
    public void BluetoothAddresses_InTheSystemsDeviceIds_AreLeftOut(string message, string expected) =>
        Assert.Equal(expected, Written(message));

    [Theory]
    [InlineData("error 0x80070005 at 2027-01-02 17:21:02")]
    [InlineData("class {00001800-0000-1000-8000-00805f9b34fb}")]
    public void OtherNumbers_AreNotTakenForAddresses(string message) => Assert.Equal(message, Written(message));

    [Theory]
    [InlineData("reading S-1-5-21-1111111111-2222222222-3333333333-1001.bin failed", "reading <account ID>.bin failed")]
    [InlineData("for S-1-12-1-1111111111-2222222222-3333333333-4444444444", "for <account ID>")]
    [InlineData("for S-1-5-18", "for S-1-5-18")] // the system itself, the same on every PC
    public void AccountIds_AreLeftOut(string message, string expected) => Assert.Equal(expected, Written(message));

    [Theory]
    [InlineData(@"No access for ALEX-PC\alex.", @"No access for <computer>\<account>.")]
    [InlineData(@"No access for alex-pc\Alex.", @"No access for <computer>\<account>.")]
    [InlineData("alex is signed in on Alex-PC", "<account> is signed in on <computer>")]
    [InlineData("alexander and ALEX-PC2", "alexander and ALEX-PC2")]
    public void TheAccountsAndTheComputersNames_AreLeftOut(string message, string expected) =>
        Assert.Equal(expected, Written(message, account: "alex", computer: "ALEX-PC"));

    [Fact]
    public void AnAccountNameThatIsAlsoAWord_LeavesTheWordInAnotherCase() =>
        Assert.Equal("It will lock for <account>", Written("It will lock for Will", account: "Will"));

    [Fact]
    public void VeryShortNames_AreLeftOutOnlyTogether() =>
        Assert.Equal(@"a PC is on, no access for <computer>\<account>",
            Written(@"a PC is on, no access for PC\a", account: "a", computer: "PC"));

    [Fact]
    public void OrdinaryLines_AndTheirDetail_PassUnchanged()
    {
        new RedactingLog(_inner.Object, "", "alex", "ALEX-PC").Write(LogDetail.Detailed, "Locked: device 1, -72 dBm at 17:21:02");

        _inner.Verify(l => l.Write(LogDetail.Detailed, "Locked: device 1, -72 dBm at 17:21:02"), Times.Once);
    }

    [Fact]
    public void Numbers_AreWrittenTheSameInEveryLanguage()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE"); // writes minus as U+2212
            _inner.Object.Info($"{-72} dBm");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        _inner.Verify(l => l.Write(LogDetail.Normal, "-72 dBm"), Times.Once);
    }

    [Fact]
    public void AProblem_SaysWhatFailedAndWhy()
    {
        _inner.Object.Problem("Saving failed", new IOException("disk full"));

        _inner.Verify(l => l.Write(LogDetail.Normal, "Saving failed: IOException: disk full"), Times.Once);
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        Assert.Throws<ArgumentNullException>(() => new RedactingLog(null!, "", "", ""));
        Assert.Throws<ArgumentNullException>(() => new RedactingLog(_inner.Object, null!, "", ""));
        Assert.Throws<ArgumentNullException>(() => new RedactingLog(_inner.Object, "", null!, ""));
        Assert.Throws<ArgumentNullException>(() => new RedactingLog(_inner.Object, "", "", null!));
    }
}
