# Verify a local publish against a separately trusted manifest. No extraction or execution.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DirectoryName,
    [switch]$PublicZip
)
$ErrorActionPreference = 'Stop'
if ($DirectoryName -notmatch '^[A-Za-z0-9_-][A-Za-z0-9_.-]*[A-Za-z0-9_-]$') { throw 'Expected a simple package name.' }
$root = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts'
$dir = Join-Path $root $DirectoryName
$manifest = "$dir.sha256"
$archive = "$dir.zip"
function Assert-Plain($item) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in package.' }
}
function Read-Tree($folder) {
    foreach ($item in Get-ChildItem -LiteralPath $folder -Force) {
        Assert-Plain $item
        if ($item.PSIsContainer) { Read-Tree $item.FullName } else { $item }
    }
}
Assert-Plain (Get-Item -LiteralPath $root -Force)
Assert-Plain (Get-Item -LiteralPath $dir -Force)
Assert-Plain (Get-Item -LiteralPath $manifest -Force)
$entries = @{}
foreach ($line in [IO.File]::ReadAllLines($manifest)) {
    if ($line -cnotmatch '^([a-f0-9]{64})  (.+)$') { throw 'Malformed manifest.' }
    $name = $Matches[2]
    if ($entries.ContainsKey($name)) { throw 'Duplicate manifest path.' }
    $entries[$name] = $Matches[1]
}
foreach ($required in 'BTM.exe','BTM.dll','BTM.Core.dll','README.txt','LICENSE') {
    if (!$entries.ContainsKey($required)) { throw 'Missing required package entry.' }
}
$files = @{}
foreach ($file in Read-Tree $dir) {
    $name = $file.FullName.Substring($dir.Length + 1).Replace('\','/')
    if (!$entries.ContainsKey($name) -or $files.ContainsKey($name)) { throw 'Unexpected file in output directory.' }
    if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $entries[$name]) { throw 'Output checksum mismatch.' }
    $files[$name] = $file.Length
}
if ($files.Count -ne $entries.Count) { throw 'Incomplete output directory.' }
if ($PublicZip) {
    if ((Test-Path -LiteralPath (Join-Path $dir 'rules')) -or
        [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $dir 'BTM.dll'))).Contains('BTM.LabProfile.json')) {
        throw 'Private input detected in public package.'
    }
    Assert-Plain (Get-Item -LiteralPath $archive -Force)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName.Replace('\','/')
            if (!$files.ContainsKey($name) -or $entry.Length -ne $files[$name]) { throw 'Unexpected or duplicate ZIP entry.' }
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne $entries[$name]) { throw 'ZIP checksum mismatch.' }
            $files.Remove($name)
        }
        if ($files.Count) { throw 'Incomplete ZIP.' }
    } finally { $zip.Dispose() }
}
Write-Host "Verified $($entries.Count) files; checked ZIP: $($PublicZip.IsPresent)"
