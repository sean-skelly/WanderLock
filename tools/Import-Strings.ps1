<#
.SYNOPSIS
    Brings translations from a CSV (made by Export-Strings.ps1) into the app's Strings.<language>.resx.

.DESCRIPTION
    For each row with a Translation, sets that string in src/WanderLock.Model/Lib/Localization/Strings.<language>.resx,
    creating the file for a new language, and records the English it was translated from so a later change to
    the English shows as "outdated". Rows with an empty Translation leave the file as it is.

    A row is skipped, with a warning, when its key isn't in Strings.resx or its {0}, {1}… placeholders differ
    from the English. Rebuild the app afterwards; the new language is used on PCs whose Windows display
    language matches, with English for anything still missing.

.PARAMETER Path
    The CSV file. Comma- or semicolon-separated (as Excel saves it in some regions), UTF-8.

.PARAMETER Language
    The language, such as de or fr. Taken from a file name like Strings.de.csv when omitted.

.PARAMETER StringsFolder
    The folder holding Strings*.resx; src/WanderLock.Model/Lib/Localization by default.

.PARAMETER Draft
    Marks every imported translation as a draft (a machine or AI translation nobody has checked yet). Without it,
    a row is a draft only if its Status column says "draft"; a reviewer changes that to "done" once checked.

.EXAMPLE
    ./tools/Import-Strings.ps1 ./Strings.fr.csv
#>
#Requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)] [string] $Path,
    [string] $Language,
    [string] $StringsFolder,
    [switch] $Draft
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'StringsResx.psm1') -Force
if (-not $StringsFolder) { $StringsFolder = Get-StringsFolder }

if (-not $Language) {
    if ((Split-Path $Path -Leaf) -match '^Strings\.(.+)\.csv$') { $Language = $Matches[1] }
    else { throw "Give -Language, or name the file Strings.<language>.csv." }
}
$null = [System.Globalization.CultureInfo]::GetCultureInfo($Language)

$firstLine = Get-Content -LiteralPath $Path -TotalCount 1 -Encoding utf8
$delimiter = if ($firstLine -match ';' -and $firstLine -notmatch ',') { ';' } else { ',' }
$rows = Import-Csv -LiteralPath $Path -Delimiter $delimiter -Encoding utf8
foreach ($column in 'Key', 'English', 'Translation') {
    if (-not ($rows | Get-Member -Name $column)) { throw "The CSV has no '$column' column." }
}

$english = Read-StringsResx (Join-Path $StringsFolder 'Strings.resx')
$target = Join-Path $StringsFolder "Strings.$Language.resx"
$entries = Read-StringsResx $target

$imported = 0; $skipped = 0; $outdated = 0
foreach ($row in $rows) {
    $translation = $row.Translation
    if ([string]::IsNullOrWhiteSpace($translation)) { continue }

    if (-not $english.Contains($row.Key)) {
        Write-Warning "$($row.Key): not in Strings.resx; skipped."
        $skipped++; continue
    }
    $current = $english[$row.Key].Value
    if ((Get-Placeholders $translation) -ne (Get-Placeholders $current)) {
        Write-Warning "$($row.Key): placeholders of `"$translation`" don't match `"$current`"; skipped."
        $skipped++; continue
    }
    if ($row.English -ne $current) {
        Write-Warning "$($row.Key): the English has changed since the export; imported, but it will show as outdated."
        $outdated++
    }

    # Records the English the translator saw, so a later change to it shows as outdated.
    $isDraft = $Draft -or ($row.PSObject.Properties['Status'] -and $row.Status -eq 'draft')
    $entries[$row.Key] = [pscustomobject] @{ Value = $translation; Comment = (New-SourceComment $row.English -Draft:$isDraft) }
    $imported++
}

Write-StringsResx $target $entries
"Strings.$Language.resx: $imported imported, $skipped skipped, $outdated from older English; $($entries.Count) of $($english.Count) strings translated."
