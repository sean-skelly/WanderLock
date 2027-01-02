#!/usr/bin/env dotnet
// Looks for personal details in what is about to be committed, or in everything that is or will be public.
//
//     dotnet run tools/FindPersonalDetails.cs -- [--message <text>] [--all]
//
// Without options, it checks the staged changes, the branch's name and the address that Git will put on the commit.
//
// It looks for:
//   - the names and Bluetooth addresses of the devices this PC knows (on Windows only)
//   - Bluetooth addresses that aren't in the last commit yet, which may be real ones from a log
//   - this PC's user name and computer name
//   - email addresses, except example.com and GitHub's no-reply addresses
//   - paths in a user profile, and this repository's own folder
//   - keys and tokens, and AI session lines
//
// The names and addresses are read from this PC each time, so none of them is written here. The output says where
// something is, but not what it is. The exit code is 1 if there is something to look at, and 2 if the check failed.
//
// Finding nothing proves little: it can't know a friend's name, or read a picture. Read the changes yourself too.
// THIRD-PARTY-NOTICES.txt is left out, because its license texts name their authors.
//
//     --message    the commit message, or any other text to check as well, such as a pull request's description
//     --all        check the whole history instead, with all branches and pull requests, and the texts on GitHub: issues,
//                  pull requests, comments, releases and the description. Needs the GitHub CLI
//
#:include PersonalDetails.cs

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;
using WanderLock.Tools;

Console.OutputEncoding = Encoding.UTF8;
var message = "";
var all = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--all": all = true; break;
        case "--message" when i + 1 < args.Length && args[i + 1].Length > 0: message = args[++i]; break;
        default: return Fail("Unknown or incomplete option. The top of FindPersonalDetails.cs lists them. If it is part of the message, put quotes around the whole message.");
    }
}

var root = Path.GetFullPath(Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? "tools", ".."));
try
{
    var own = OperatingSystem.IsWindows() ? DevicesOfThisPC() : new OwnDevices([], []);
    var committed = Run("git", ["grep", "-h", "-I", "-E", "([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}", "HEAD"], mayFail: true); // fails if there is none
    var details = new PersonalDetails(root, Environment.UserName, Environment.MachineName, own,
        PersonalDetails.Address().Matches(committed).Select(match => match.Value));

    var found = details.Find(message, _ => "the message");
    found.AddRange(all ? InEverything(details) : InTheCommit(details));

    var known = $"{own.Names.Count} device names and {own.Addresses.Count} addresses from this PC" +
        (own.SkippedNames > 0 ? $" ({own.SkippedNames} names are too short or too common to look for)" : "");
    if (found.Count == 0)
    {
        Console.WriteLine($"Nothing found. Compared with {known}. Read the changes yourself too.");
        return 0;
    }

    var groups = found.GroupBy(finding => finding).OrderBy(group => group.Key.What).ThenBy(group => group.Key.Where).ToList();
    var width = groups.Max(group => group.Key.What.Length);
    Console.WriteLine($"Times  {"What".PadRight(width)}  Where");
    foreach (var group in groups) Console.WriteLine($"{group.Count(),5}  {group.Key.What.PadRight(width)}  {group.Key.Where}");
    Console.WriteLine($"Compared with {known}.");
    return 1;
}
catch (InvalidOperationException error)
{
    return Fail(error.Message);
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 2;
}

List<Finding> InTheCommit(PersonalDetails details)
{
    var diff = Run("git", ["-c", "core.quotePath=false", "diff", "--cached", "-U0", "--text", "--no-color", "--no-ext-diff", "--", .. ChangesToCheck()]);
    if (diff.Length == 0 && message.Length == 0) Console.WriteLine("Nothing is staged.");
    var author = $"{Run("git", ["config", "user.name"], mayFail: true).Trim()} <{Run("git", ["config", "user.email"], mayFail: true).Trim()}>";
    return
    [
        .. details.Find(diff, Places.InDiff, isDiff: true),
        .. details.Find(Run("git", ["branch", "--show-current"]), _ => "the branch's name"),
        .. details.Find(author, _ => "Git's user.name or user.email"),
    ];
}

List<Finding> InEverything(PersonalDetails details)
{
    // The commits of pull requests stay public on GitHub after their branches are deleted.
    var pulls = Run("git", ["ls-remote", "origin", "refs/pull/*/head"])
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t')[0]).ToList();
    if (pulls.Count > 0) Run("git", ["fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "origin", .. pulls]);

    var history = Task.Run(() => details.Find(
        Run("git", ["-c", "core.quotePath=false", "log", "--all", .. pulls, "--format=COMMIT %h%n%an <%ae>%n%cn <%ce>%n%B", "-p", "--text",
            "--no-color", "--no-ext-diff", "--", .. ChangesToCheck()]),
        Places.InHistory, isDiff: true));

    // Each text goes under a line that starts with the character U+0001, for Places.OnGitHub.
    (string Path, string Query)[] texts =
    [
        ("/issues?state=all&per_page=100", """.[] | "\u0001issue or pull request \(.number)\n\(.title)\n\(.body // "")" """),
        ("/issues/comments?per_page=100", """.[] | "\u0001comment \(.html_url)\n\(.body // "")" """),
        ("/pulls/comments?per_page=100", """.[] | "\u0001review comment \(.html_url)\n\(.body // "")" """),
        ("/releases?per_page=100", """.[] | "\u0001release \(.tag_name)\n\(.name)\n\(.body // "")" """),
        ("", """ "\u0001the repository description\n\(.description // "")\n\(.homepage // "")" """),
    ];
    var gitHub = texts.Select(text => Task.Run(() => details.Find(
        Run(GitHubCli(), ["api", "--paginate", "repos/{owner}/{repo}" + text.Path, "--jq", text.Query]), Places.OnGitHub))).ToList();

    return [.. history.GetAwaiter().GetResult(), .. gitHub.SelectMany(task => task.GetAwaiter().GetResult())];
}

static string[] ChangesToCheck() => [".", ":(exclude)THIRD-PARTY-NOTICES.txt"];

// An app that was open when the GitHub CLI was installed doesn't have it in its path yet.
static string GitHubCli()
{
    var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI", "gh.exe");
    return File.Exists(installed) ? installed : "gh";
}

// Runs a program in the repository's folder, and gives its output.
string Run(string program, IEnumerable<string> arguments, bool mayFail = false)
{
    var start = new ProcessStartInfo(program, arguments)
    {
        WorkingDirectory = root,
        RedirectStandardOutput = true,
        StandardOutputEncoding = Encoding.UTF8,
    };
    try
    {
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 && !mayFail)
            throw new InvalidOperationException($"The check isn't complete: {Path.GetFileNameWithoutExtension(program)} {start.ArgumentList[0]} failed.");
        return output.ReplaceLineEndings("\n");
    }
    catch (Win32Exception)
    {
        throw new InvalidOperationException($"The check isn't complete: {Path.GetFileNameWithoutExtension(program)} is missing.");
    }
}

// The devices that are paired, and those that Windows still knows from before.
[SupportedOSPlatform("windows")]
static OwnDevices DevicesOfThisPC()
{
    const string BluetoothClass = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}";
    var names = new List<string>();
    var addresses = new List<string>();

    using var paired = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices");
    foreach (var address in paired?.GetSubKeyNames() ?? [])
    {
        if (address.Length == 12 && address.All(char.IsAsciiHexDigit)) addresses.Add(address);
        using var device = paired!.OpenSubKey(address);
        foreach (var value in new[] { "Name", "FriendlyName" })
        {
            if (device?.GetValue(value) is byte[] name) names.Add(Encoding.UTF8.GetString(name));
        }
    }

    // What the Device Manager lists under Bluetooth, hidden devices too: kind of connection, device, instance.
    using var connections = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum");
    foreach (var connection in connections?.GetSubKeyNames() ?? [])
    {
        using var devices = connections!.OpenSubKey(connection);
        foreach (var id in devices?.GetSubKeyNames() ?? [])
        {
            if (OwnDevices.AddressIn(id) is not { Length: > 0 } address) continue;
            using var instances = devices!.OpenSubKey(id);
            foreach (var instance in instances?.GetSubKeyNames() ?? [])
            {
                using var device = instances!.OpenSubKey(instance);
                if (!BluetoothClass.Equals(device?.GetValue("ClassGUID") as string, StringComparison.OrdinalIgnoreCase)) continue;
                addresses.Add(address);
                names.Add(OwnDevices.DisplayName(device!.GetValue("FriendlyName") as string ?? "", device.GetValue("DeviceDesc") as string ?? ""));
            }
        }
    }
    return OwnDevices.From(names, addresses);
}