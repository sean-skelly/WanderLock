using System.Globalization;

namespace WanderLock.Test.Services;

/// <summary>
/// What must not reach a log file, because people attach logs to public issues: paths that name the user, and
/// Bluetooth addresses.
/// </summary>
public class RedactingLogTests
{
    private readonly Mock<ILog> _inner = new();

    private string Written(string message, string userFolder = @"C:\Users\Alex Doe")
    {
        new RedactingLog(_inner.Object, userFolder).Write(LogDetail.Normal, message);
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

    [Fact]
    public void OrdinaryLines_AndTheirDetail_PassUnchanged()
    {
        new RedactingLog(_inner.Object, "").Write(LogDetail.Detailed, "Locked: device 1, -72 dBm at 17:21:02");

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
        Assert.Throws<ArgumentNullException>(() => new RedactingLog(null!, ""));
        Assert.Throws<ArgumentNullException>(() => new RedactingLog(_inner.Object, null!));
    }
}
