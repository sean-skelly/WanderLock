<#
.SYNOPSIS
    Lists the app's UI strings for translators: one CSV per language.

.DESCRIPTION
    Reads src/WanderLock.Model/Lib/Localization/Strings.resx (English) and Strings.<language>.resx, and writes
    Strings.<language>.csv with one row per English string:

        Key          the string's key (don't change it)
        English      the English text
        Translation  the current translation; fill in or correct this column
        Status       missing  - not translated yet (the app shows English)
                     outdated - the English has changed since it was translated
                     draft    - a machine or AI translation nobody has checked yet; correct it if
                                needed and change the status to done
                     done     - translated from the current English and checked
        Note         where the string appears and what {0}, {1}… stand for

    Keep {0}, {1}… in the translation; the import rejects a translation whose placeholders differ.
    Edit the CSV in Excel (save as "CSV UTF-8") or any text editor, then run Import-Strings.ps1.

.PARAMETER Language
    One or more languages, such as de, fr or zh-Hans. A new language starts with every string "missing".
    Omit to export every language that has a Strings.<language>.resx.

.PARAMETER OutputFolder
    Where to write the CSV files; the current folder by default.

.PARAMETER ToDo
    Only list the strings that are missing, outdated or drafts.

.PARAMETER StringsFolder
    The folder holding Strings*.resx; src/WanderLock.Model/Lib/Localization by default.

.EXAMPLE
    ./tools/Export-Strings.ps1 -Language fr
    Starts a French translation: Strings.fr.csv lists every string as missing.

.EXAMPLE
    ./tools/Export-Strings.ps1 -ToDo
    Writes a CSV per existing language with only what still needs translating, and prints a summary.
#>
#Requires -Version 7
[CmdletBinding()]
param(
    [string[]] $Language,
    [string] $OutputFolder = (Get-Location).Path,
    [switch] $ToDo,
    [string] $StringsFolder
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'StringsResx.psm1') -Force
if (-not $StringsFolder) { $StringsFolder = Get-StringsFolder }

$english = Read-StringsResx (Join-Path $StringsFolder 'Strings.resx')
if (-not $Language) {
    $Language = Get-ChildItem $StringsFolder -Filter 'Strings.*.resx' | ForEach-Object { $_.Name.Split('.')[1] } | Sort-Object
}
New-Item -ItemType Directory -Force $OutputFolder | Out-Null

$summary = foreach ($lang in $Language) {
    $null = [System.Globalization.CultureInfo]::GetCultureInfo($lang) # rejects an unknown language name
    $translated = Read-StringsResx (Join-Path $StringsFolder "Strings.$lang.resx")

    $rows = foreach ($key in $english.Keys) {
        $source = $english[$key]
        $entry = $translated[$key]
        $status =
            if (-not $entry) { 'missing' }
            elseif ((Get-SourceEnglish $entry) -ne $source.Value) { 'outdated' }
            elseif (Test-Draft $entry) { 'draft' }
            else { 'done' }
        [pscustomobject] @{
            Key         = $key
            English     = $source.Value
            Translation = if ($entry) { $entry.Value } else { '' }
            Status      = $status
            Note        = $source.Comment
        }
    }

    $counts = $rows | Group-Object Status -AsHashTable
    $written = if ($ToDo) { @($rows | Where-Object Status -ne 'done') } else { @($rows) }
    $path = Join-Path $OutputFolder "Strings.$lang.csv"
    $written | Export-Csv -LiteralPath $path -Encoding utf8BOM

    [pscustomobject] @{
        Language = $lang
        Done     = if ($counts -and $counts['done']) { $counts['done'].Count } else { 0 }
        Outdated = if ($counts -and $counts['outdated']) { $counts['outdated'].Count } else { 0 }
        Draft    = if ($counts -and $counts['draft']) { $counts['draft'].Count } else { 0 }
        Missing  = if ($counts -and $counts['missing']) { $counts['missing'].Count } else { 0 }
        File     = $path
    }
}

$summary | Format-Table -AutoSize
