<#
.SYNOPSIS
    Lists the Apple models that the app has no name for yet.

.DESCRIPTION
    Downloads AppleDB's list of devices (api.appledb.dev) and compares it with the models in
    src/WanderLock.Model/Lib/Bluetooth/AppleModelNames.cs and MacModelNames.cs. Run it after Apple has released new
    devices, then add the missing ones to those files by hand: AppleDB's names can differ from Apple's own.

    It changes no files. Left out: what was never released, and what is from before 2012, since few of those devices
    have Bluetooth LE.

.EXAMPLE
    ./tools/Find-AppleModels.ps1
#>
#Requires -Version 7
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$folder = Join-Path $PSScriptRoot '../src/WanderLock.Model/Lib/Bluetooth'
$known = [Collections.Generic.HashSet[string]]::new()
foreach ($file in 'AppleModelNames.cs', 'MacModelNames.cs') {
    foreach ($entry in [regex]::Matches((Get-Content (Join-Path $folder $file) -Raw), '\["([A-Za-z]+\d+,\d+)"\] = ')) {
        [void] $known.Add($entry.Groups[1].Value)
    }
}
if ($known.Count -eq 0) { throw "No model names found in $folder. Has their format changed?" }

$devices = Invoke-RestMethod 'https://api.appledb.dev/device/main.json'
$missing = foreach ($device in $devices) {
    $released = "$(@($device.released)[0])"
    if ($released -lt '2012') { continue } # empty if it was never released
    foreach ($model in $device.identifier) {
        if ($model -cnotmatch '^(iPhone|iPad|iPod|Watch|AppleTV|AudioAccessory|i?Mac[A-Za-z]*)\d+,\d+$' -or $known.Contains($model)) { continue }
        [pscustomobject] @{ Model = $model; Name = $device.name; Released = $released }
    }
}

if (-not $missing) {
    Write-Host "Nothing is missing: the app has a name for every model in AppleDB's list."
    return
}
$missing | Sort-Object { $_.Model -replace '\d.*' }, { [int] ($_.Model -replace '^\D+|,.*') }, { [int] ($_.Model -replace '.*,') }
