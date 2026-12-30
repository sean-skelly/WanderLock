# Reads and writes the app's string files (src/WanderLock.Model/Lib/Localization/Strings*.resx).
# Used by Export-Strings.ps1 and Import-Strings.ps1.

Set-StrictMode -Version Latest

# A translated entry's comment records the English it was made from: "en: <English>" (see Strings.SourceCommentPrefix).
$script:SourcePrefix = 'en: '

function Get-StringsFolder {
    Join-Path $PSScriptRoot '..\src\WanderLock.Model\Lib\Localization' | Resolve-Path | Select-Object -ExpandProperty Path
}

function Get-StringsPath([string] $Language) {
    $folder = Get-StringsFolder
    if ([string]::IsNullOrEmpty($Language)) { Join-Path $folder 'Strings.resx' }
    else { Join-Path $folder "Strings.$Language.resx" }
}

function Get-TranslatedLanguages {
    Get-ChildItem (Get-StringsFolder) -Filter 'Strings.*.resx' |
        ForEach-Object { $_.Name.Split('.')[1] } | Sort-Object
}

# Returns an ordered dictionary: key -> [pscustomobject] @{ Value; Comment }.
function Read-StringsResx([string] $Path) {
    $entries = [ordered]@{}
    if (-not (Test-Path $Path)) { return $entries }
    [xml] $xml = Get-Content -LiteralPath $Path -Raw -Encoding utf8
    foreach ($data in $xml.root.data) {
        $comment = if ($data.SelectSingleNode('comment')) { $data.comment } else { $null }
        $entries[$data.name] = [pscustomobject] @{ Value = [string] $data.value; Comment = $comment }
    }
    $entries
}

# Writes entries (key -> @{ Value; Comment }) sorted by key, as a standard .resx file.
function Write-StringsResx([string] $Path, $Entries) {
    $settings = [System.Xml.XmlWriterSettings]::new()
    $settings.Indent = $true
    $settings.Encoding = [System.Text.UTF8Encoding]::new($true)
    $writer = [System.Xml.XmlWriter]::Create($Path, $settings)
    try {
        $writer.WriteStartDocument()
        $writer.WriteStartElement('root')
        foreach ($header in @(
                @('resmimetype', 'text/microsoft-resx'),
                @('version', '2.0'),
                @('reader', 'System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089'),
                @('writer', 'System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089'))) {
            $writer.WriteStartElement('resheader')
            $writer.WriteAttributeString('name', $header[0])
            $writer.WriteElementString('value', $header[1])
            $writer.WriteEndElement()
        }
        foreach ($key in ($Entries.Keys | Sort-Object)) {
            $entry = $Entries[$key]
            $writer.WriteStartElement('data')
            $writer.WriteAttributeString('name', $key)
            $writer.WriteAttributeString('xml', 'space', $null, 'preserve')
            $writer.WriteElementString('value', $entry.Value)
            if ($entry.Comment) { $writer.WriteElementString('comment', $entry.Comment) }
            $writer.WriteEndElement()
        }
        $writer.WriteEndElement()
        $writer.WriteEndDocument()
    }
    finally {
        $writer.Dispose()
    }
}

# The {0}, {1}… placeholders in a text, sorted, as one string for comparison.
function Get-Placeholders([string] $Text) {
    ([regex]::Matches($Text, '\{(\d+)(?:[,:][^}]*)?\}') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique) -join ','
}

# A draft (machine or AI translation not yet checked by a speaker of the language) ends its comment with this line.
$script:DraftMarker = "`n[draft]"

function New-SourceComment([string] $English, [switch] $Draft) {
    $script:SourcePrefix + $English + $(if ($Draft) { $script:DraftMarker } else { '' })
}

# Whether a translation is a draft that still needs checking.
function Test-Draft($Entry) { [bool] ($Entry.Comment -and $Entry.Comment.EndsWith($script:DraftMarker)) }

# The English a translation was made from, or $null.
function Get-SourceEnglish($Entry) {
    if (-not ($Entry.Comment -and $Entry.Comment.StartsWith($script:SourcePrefix))) { return $null }
    $source = $Entry.Comment.Substring($script:SourcePrefix.Length)
    if ($source.EndsWith($script:DraftMarker)) { $source = $source.Substring(0, $source.Length - $script:DraftMarker.Length) }
    $source
}

Export-ModuleMember -Function Get-StringsFolder, Get-StringsPath, Get-TranslatedLanguages, Read-StringsResx,
    Write-StringsResx, Get-Placeholders, New-SourceComment, Get-SourceEnglish, Test-Draft
