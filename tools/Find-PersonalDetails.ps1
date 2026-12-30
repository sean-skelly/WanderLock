<#
.SYNOPSIS
    Looks for personal details in what is about to be committed, or in everything that is or will be public.

.DESCRIPTION
    Without parameters, checks the staged changes, the branch's name and the address that Git will put on the commit.

    It looks for:
      - the names and Bluetooth addresses of the devices this PC knows
      - Bluetooth addresses that aren't in the last commit yet, which may be real ones from a log
      - this PC's user name and computer name
      - email addresses, except example.com and GitHub's no-reply addresses
      - paths in a user profile, and this repository's own folder
      - keys and tokens, and AI session lines

    The names and addresses are read from this PC each time, so none of them is written here. The output says where
    something is, but not what it is. The exit code is 1 if there is something to look at.

    Finding nothing proves little: it can't know a friend's name, or read a picture. Read the changes yourself too.
    THIRD-PARTY-NOTICES.txt is left out, because its license texts name their authors.

.PARAMETER Message
    The commit message, or any other text to check as well, such as a pull request's description.

.PARAMETER All
    Check the whole history instead, with all branches and pull requests, and the texts on GitHub: issues, pull
    requests, comments, releases and the description. Needs the GitHub CLI.

.EXAMPLE
    ./tools/Find-PersonalDetails.ps1

.EXAMPLE
    ./tools/Find-PersonalDetails.ps1 -All
#>
#Requires -Version 7
[CmdletBinding()]
param(
    [string] $Message,
    [switch] $All
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$leftOut = ':(exclude)THIRD-PARTY-NOTICES.txt'
$addressPattern = '(?<![0-9A-Fa-f:-])(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f:-])'

function Invoke-Git {
    $output = git -C $root @args
    if ($LASTEXITCODE -ne 0) { throw "git $($args[0]) failed" }
    $output -join "`n"
}

function Get-OwnDevices {
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $addresses = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

    foreach ($key in Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices' -ErrorAction Ignore) {
        if ($key.PSChildName -match '^[0-9a-f]{12}$') { [void] $addresses.Add($key.PSChildName) }
        foreach ($value in 'Name', 'FriendlyName') {
            if ($key.GetValue($value) -is [byte[]]) {
                [void] $names.Add([Text.Encoding]::UTF8.GetString($key.GetValue($value)).Trim([char] 0, ' '))
            }
        }
    }
    foreach ($device in Get-PnpDevice -Class Bluetooth -ErrorAction Ignore) {
        if ($device.InstanceId -match 'DEV_([0-9A-F]{12})') {
            [void] $addresses.Add($Matches[1])
            if ($device.FriendlyName) { [void] $names.Add($device.FriendlyName) }
        }
    }

    # Very short names, and devices that are only called what they are, would be found everywhere.
    $generic = '^(iPhone|iPad|Apple Watch|Phone|Watch|Tag|Headphones|Headset|Keyboard|Mouse|Bluetooth.*)$'
    $usable = @($names | Where-Object { $_.Length -ge 4 -and $_ -notmatch $generic })
    @{ Names = $usable; Skipped = @($names | Where-Object { $_ }).Count - $usable.Count; Addresses = @($addresses) }
}

function Get-AnyOf([string[]] $texts) {
    '(?i)(?<![A-Za-z0-9])(?:' + (($texts | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')(?![A-Za-z0-9])'
}

$own = Get-OwnDevices
$checks = [ordered] @{
    'email address' = '(?i)[a-z0-9._%+-]+@(?!example\.(?:com|org|net)\b|users\.noreply\.github\.com\b)(?!github\.com\b(?<=(?:noreply|git)@github\.com))[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}\b'
    'path in a user profile' = '(?i)(?:\b[a-z]:[\\/]+Users|(?<![\w.])/(?:Users|home|c/Users))[\\/]+(?!Public\b)[\w.-]+'
    "this repository's folder" = '(?i)' + ([regex]::Escape($root) -replace '(\\\\|/)', '[\\/]+')
    'key or token' = 'gh[pousr]_[A-Za-z0-9]{30,}|github_pat_\w{20,}|AKIA[0-9A-Z]{16}|sk-[A-Za-z0-9_-]{30,}|-----BEGIN [A-Z ]*PRIVATE KEY'
    'AI session line' = '(?i)co-authored-by[:].*(?:claude|anthropic|copilot|openai|codex|cursor)|generated with \[|claude\.ai/(?:code|chat|share)'
}
if ($env:USERNAME) { $checks['user name'] = Get-AnyOf $env:USERNAME }
if ($env:COMPUTERNAME) { $checks['computer name'] = Get-AnyOf $env:COMPUTERNAME }
if ($own.Names) { $checks['name of one of your devices'] = Get-AnyOf $own.Names }
if ($own.Addresses) {
    $checks['address of one of your devices'] = '(?i)(?<![0-9a-f])(?:' +
        (($own.Addresses | ForEach-Object { ($_ -split '(..)' -ne '') -join '[:-]?' }) -join '|') + ')(?![0-9a-f])'
}

$committed = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($match in [regex]::Matches((git -C $root grep -h -I -E '([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}' HEAD) -join "`n", $addressPattern)) {
    [void] $committed.Add($match.Value)
}

$found = [Collections.Generic.List[object]]::new()

# Looks through a text, and lets $locate turn the text before a match into the place to report.
function Find-In([string] $text, [scriptblock] $locate, [switch] $isDiff) {
    $add = {
        param($what, $match)
        $line = $text.LastIndexOf("`n", [Math]::Max($match.Index - 1, 0)) + 1
        if ($isDiff -and $text[$line] -eq '-') { return } # a removed line: reported where it was added
        $where = & $locate $text.Substring(0, $match.Index)
        foreach ($pattern in $checks.Values) { $where = $where -replace $pattern, '***' } # a file's name can hold one too
        $found.Add([pscustomobject] @{ What = $what; Where = $where })
    }
    foreach ($check in $checks.GetEnumerator()) {
        foreach ($match in [regex]::Matches($text, $check.Value)) { & $add $check.Key $match }
    }
    foreach ($match in [regex]::Matches($text, $addressPattern)) {
        if (-not $committed.Contains($match.Value) -and $own.Addresses -notcontains ($match.Value -replace '[:-]')) { & $add 'unknown address: made up?' $match }
    }
}

function Get-Last([string] $before, [string] $pattern) {
    $match = [regex]::Match($before, $pattern, 'RightToLeft, Multiline')
    if ($match.Success) { $match.Groups[1].Value } else { '' }
}

if ($Message) { Find-In $Message { 'the message' } }

if (-not $All) {
    $diff = Invoke-Git -c core.quotePath=false diff --cached -U0 --text --no-color --no-ext-diff '--' . $leftOut
    if (-not $diff -and -not $Message) { Write-Host 'Nothing is staged.' }
    Find-In $diff -isDiff {
        param($before)
        $file = Get-Last $before '^\+\+\+ b/(.*?)\t?$'
        $hunk = [regex]::Match($before, '^@@ \S+ \+(\d+).*$', 'RightToLeft, Multiline')
        if (-not $hunk.Success -or $hunk.Index -lt $before.LastIndexOf("`ndiff --git ")) { return "a file's name" }
        "${file}:$([int] $hunk.Groups[1].Value + [regex]::Matches($before.Substring($hunk.Index), '\n\+').Count - 1)"
    }
    Find-In (Invoke-Git branch --show-current) { "the branch's name" }
    Find-In "$(git -C $root config user.name) <$(git -C $root config user.email)>" { "Git's user.name or user.email" }
}
else {
    # The commits of pull requests stay public on GitHub after their branches are deleted.
    $pulls = @((git -C $root ls-remote origin 'refs/pull/*/head') | ForEach-Object { ($_ -split '\s')[0] } | Where-Object { $_ })
    if ($pulls) { git -C $root fetch --quiet --no-tags --no-write-fetch-head origin @pulls }

    $history = Invoke-Git -c core.quotePath=false log --all @pulls '--format=COMMIT %h%n%an <%ae>%n%cn <%ce>%n%B' -p --text --no-color --no-ext-diff '--' . $leftOut
    Find-In $history -isDiff {
        param($before)
        $commit = Get-Last $before '^COMMIT ([0-9a-f]+)$'
        $file = $before.LastIndexOf("`ndiff --git ") -gt $before.LastIndexOf("`nCOMMIT ") ? (Get-Last $before '^diff --git a/.* b/(.*)$') : 'message or author'
        "commit $commit, $file"
    }

    $gh = (Get-Command gh -ErrorAction Ignore)?.Source ?? "$env:ProgramFiles\GitHub CLI\gh.exe"
    if (-not (Test-Path $gh)) { throw 'The history is checked, but not the texts on GitHub: the GitHub CLI is missing.' }
    $texts = [ordered] @{
        'issues?state=all&per_page=100' = '.[] | "\u0001issue or pull request \(.number)\n\(.title)\n\(.body // "")"'
        'issues/comments?per_page=100' = '.[] | "\u0001comment \(.html_url)\n\(.body // "")"'
        'pulls/comments?per_page=100' = '.[] | "\u0001review comment \(.html_url)\n\(.body // "")"'
        'releases?per_page=100' = '.[] | "\u0001release \(.tag_name)\n\(.name)\n\(.body // "")"'
        '' = '"\u0001the repository description\n\(.description // "")\n\(.homepage // "")"'
    }
    Push-Location $root
    try {
        foreach ($text in $texts.GetEnumerator()) {
            $answer = & $gh api --paginate "repos/{owner}/{repo}/$($text.Key)".TrimEnd('/') --jq $text.Value
            if ($LASTEXITCODE -ne 0) { throw 'The history is checked, but GitHub did not answer. Is the GitHub CLI signed in?' }
            Find-In ($answer -join "`n") { param($before) Get-Last $before '^\u0001(.*)$' }
        }
    }
    finally { Pop-Location }
}

$known = "$($own.Names.Count) device names and $($own.Addresses.Count) addresses from this PC"
if ($own.Skipped) { $known += " ($($own.Skipped) names are too short or too common to look for)" }
if ($found.Count -eq 0) {
    Write-Host "Nothing found. Compared with $known. Read the changes yourself too."
    exit 0
}
$found | Group-Object What, Where | ForEach-Object {
    [pscustomobject] @{ Times = $_.Count; What = $_.Group[0].What; Where = $_.Group[0].Where }
} | Format-Table -AutoSize -Wrap | Out-Host
Write-Host "Compared with $known."
exit 1
