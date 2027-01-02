using WanderLock.Tools;

namespace WanderLock.Test.Tools;

/// <summary>
/// What <c>tools/FindPersonalDetails.cs</c> looks for, in <c>tools/PersonalDetails.cs</c>. Every detail here is made up,
/// and put together from parts: otherwise the script would find it in this file.
/// </summary>
public sealed class PersonalDetailsTests
{
    private const string UnknownAddress = "unknown address: made up?";

    private static readonly string OwnAddress = string.Join(':', "02", "AB", "CD", "00", "00", "01");
    private static readonly string OtherAddress = string.Join(':', "02", "AB", "CD", "00", "00", "02");
    private static readonly string CommittedAddress = string.Join(':', "00", "11", "22", "33", "44", "55");
    private static readonly string Email = "someone" + "@" + "mail.test";

    private static PersonalDetails Details(string root = @"D:\Code\MyRepo") => new(root, "somebody", "MADEUP-PC",
        new OwnDevices(["Somebody's Phone"], [OwnAddress.Replace(":", "")]), [CommittedAddress]);

    private static List<string> KindsIn(string text) => [.. Details().Find(text, _ => "here").Select(found => found.What)];

    public static TheoryData<string, string> EachKind => new()
    {
        { "email address", $"write to {Email}." },
        { "path in a user profile", @"C:\" + @"Users\someone\notes.txt" },
        { "path in a user profile", @"C:\\" + @"Users\\someone" },
        { "path in a user profile", "C:/" + "Users/someone" },
        { "path in a user profile", "/c/" + "Users/someone" },
        { "path in a user profile", "see /" + "home/someone/notes" },
        { "path in a user profile", "see /" + "Users/someone/notes" },
        { "this repository's folder", @"D:\Code\MyRepo\src" },
        { "this repository's folder", @"d:\\code\\myrepo" },
        { "this repository's folder", "D:/Code/MyRepo" },
        { "key or token", "ghp" + "_" + new string('a', 36) },
        { "key or token", "github" + "_pat_" + new string('a', 22) },
        { "key or token", "AKIA" + new string('A', 16) },
        { "key or token", "sk" + "-" + new string('a', 30) },
        { "key or token", "-----BEGIN RSA " + "PRIVATE KEY-----" },
        { "AI session line", "Co-Authored-" + "By: Claude <x>" },
        { "AI session line", "Generated " + "with [something]" },
        { "AI session line", "https://claude" + ".ai/code/abc" },
        { "user name", "asked Somebody about it" },
        { "computer name", "on madeup-pc today" },
        { "name of one of your devices", "the log says somebody's phone" },
        { "address of one of your devices", OwnAddress },
        { "address of one of your devices", OwnAddress.Replace(':', '-').ToLowerInvariant() },
        { "address of one of your devices", OwnAddress.Replace(":", "") },
        { UnknownAddress, OtherAddress },
        { UnknownAddress, OtherAddress.Replace(':', '-') },
    };

    [Theory]
    [MemberData(nameof(EachKind))]
    public void EachKindOfDetail_IsFound(string kind, string text)
    {
        Assert.Contains(kind, KindsIn(text));
    }

    [Theory]
    [InlineData("name@example.com")]
    [InlineData("123+someone@users.noreply.github.com")]
    [InlineData("noreply@github.com")]
    [InlineData("git@github.com:owner/repo.git")]
    [InlineData(@"C:\Users\Public\Documents")]
    [InlineData("src/home/page.cs")]
    [InlineData("somebodyelse, MADEUP-PC2")]
    [InlineData("00:11:22:33:44:55")] // in the last commit already
    [InlineData("a SHA-256 of 00:11:22:33:44:55:66:77")]
    [InlineData("risk-free, and a key for the door")]
    public void WhatIsNotPersonal_IsNotFound(string text)
    {
        Assert.Empty(KindsIn(text));
    }

    [Fact]
    public void AnOwnAddress_IsNotAlsoUnknown()
    {
        Assert.DoesNotContain(UnknownAddress, KindsIn(OwnAddress));
    }

    [Fact]
    public void WithoutAUserNameOrDevices_NothingElseIsFound()
    {
        // An empty name must not turn into a pattern that matches everywhere.
        var details = new PersonalDetails(@"D:\Code\MyRepo", "", "", new OwnDevices([], []), []);

        Assert.Empty(details.Find("just a text", _ => "here"));
    }

    [Fact]
    public void EveryOccurrence_IsFound()
    {
        Assert.Equal(["email address", "email address"], KindsIn($"{Email}\n{Email}"));
    }

    [Fact]
    public void ThePlace_ComesFromTheTextBeforeTheDetail()
    {
        var found = Assert.Single(Details().Find($"first {Email}", before => $"after '{before}'"));

        Assert.Equal(new Finding("email address", "after 'first '"), found);
    }

    [Fact]
    public void ThePlace_NeverShowsADetail()
    {
        // A file's name can hold one too.
        var found = Assert.Single(Details().Find(Email, _ => $"notes of SOMEBODY, {Email}, {OtherAddress}.txt"));

        Assert.Equal("notes of ***, ***, ***.txt", found.Where);
    }

    // ----- Places in a diff -----

    private static string Diff(string file, params string[] lines) =>
        $"diff --git a/{file} b/{file}\nindex 1..2 100644\n--- a/{file}\n+++ b/{file}\n{string.Join('\n', lines)}";

    private static List<string> PlacesInDiff(string diff) =>
        [.. Details().Find(diff, Places.InDiff, isDiff: true).Select(found => found.Where)];

    [Fact]
    public void InADiff_ThePlaceIsTheFileAndLine()
    {
        var diff = Diff("docs/a.md", "@@ -1 +1 @@", "+nothing", "@@ -7,0 +12,3 @@ heading", "+one", "+two", $"+{Email}")
            + "\n" + Diff("b.cs", "@@ -3,2 +3 @@", "-old", "-older", $"+{Email}");

        Assert.Equal(["docs/a.md:14", "b.cs:3"], PlacesInDiff(diff));
    }

    [Fact]
    public void InADiff_ARemovedLine_IsNotReported()
    {
        Assert.Empty(PlacesInDiff(Diff("a.md", "@@ -1 +0,0 @@", $"-{Email}")));
    }

    [Fact]
    public void InADiff_AFilesName_IsReportedWithoutTheName()
    {
        var places = PlacesInDiff(Diff("b.cs", "@@ -1 +1 @@", "+x") + "\n" + Diff("somebody.txt", "@@ -0,0 +1 @@", "+x"));

        Assert.NotEmpty(places);
        Assert.All(places, place => Assert.Equal("a file's name", place));
    }

    [Fact]
    public void InTheHistory_ThePlaceIsTheCommitAndFile()
    {
        var history = $"COMMIT abc1234\nA <a@example.com>\nA <a@example.com>\nA title\n\n{Diff("a.md", "@@ -0,0 +1 @@", $"+{Email}")}\n"
            + $"COMMIT def5678\nA <{Email}>\nA <a@example.com>\nAnother title\n\n{Diff("b.md", "@@ -0,0 +1 @@", "+x")}";

        Assert.Equal(["commit abc1234, a.md", "commit def5678, message or author"],
            Details().Find(history, Places.InHistory, isDiff: true).Select(found => found.Where));
    }

    [Fact]
    public void OnGitHub_ThePlaceIsTheHeadingAbove()
    {
        var texts = $"\u0001issue or pull request 1\nA title\nNothing\n\u0001issue or pull request 2\nA title\n{Email}";

        Assert.Equal(["issue or pull request 2"], Details().Find(texts, Places.OnGitHub).Select(found => found.Where));
    }

    // ----- This PC's devices -----

    [Fact]
    public void DeviceNames_ThatAreTooShortOrTooCommon_AreCountedAsSkipped()
    {
        var devices = OwnDevices.From(["Somebody's Phone", "SOMEBODY'S PHONE", "Tag", "ab", "iphone", "Bluetooth Radio", "", " "], []);

        Assert.Equal(["Somebody's Phone"], devices.Names);
        Assert.Equal(4, devices.SkippedNames);
    }

    [Theory]
    [InlineData(@"BTHENUM\DEV_02ABCD000001\7&1&0&BLUETOOTHDEVICE", "02ABCD000001")]
    [InlineData(@"BTHLE\Dev_02abcd000001\7&1&0", "02abcd000001")]
    [InlineData(@"PCI\VEN_8086&DEV_1234\3&1", "")]
    public void TheAddress_IsReadFromADevicesId(string id, string address)
    {
        Assert.Equal(address, OwnDevices.AddressIn(id));
    }

    [Theory]
    [InlineData("Somebody's Phone", "@bth.inf,%x%;Generic", "Somebody's Phone")]
    [InlineData("", "@bth.inf,%x%;Somebody's Phone", "Somebody's Phone")]
    [InlineData("", "Somebody's Phone", "Somebody's Phone")]
    [InlineData("", "", "")]
    public void ADevicesName_IsItsFriendlyNameOrElseItsDescription(string friendlyName, string description, string expected)
    {
        // As Windows shows it.
        Assert.Equal(expected, OwnDevices.DisplayName(friendlyName, description));
    }
}