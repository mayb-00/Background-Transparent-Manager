# Verify a local publish against a separately trusted manifest. No extraction or execution.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DirectoryName,
    [switch]$PublicZip,
    [switch]$PublicTree,
    [string]$PackageRoot,
    [string]$ManifestSha256
)
$ErrorActionPreference = 'Stop'
if (!$PSBoundParameters.ContainsKey('PackageRoot')) { $PackageRoot = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts' }
if ($DirectoryName -notmatch '^[A-Za-z0-9_-][A-Za-z0-9_.-]*[A-Za-z0-9_-]$') { throw 'Expected a simple package name.' }
if ($PackageRoot -notmatch '^[A-Za-z]:[\\/]') { throw 'Use an absolute local package root.' }
$root = [IO.Path]::GetFullPath($PackageRoot)
if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).DriveType -ne [IO.DriveType]::Fixed) { throw 'Use a fixed local drive.' }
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
for ($parent = [IO.DirectoryInfo]::new($root); $parent; $parent = $parent.Parent) { Assert-Plain $parent }
Assert-Plain (Get-Item -LiteralPath $dir -Force)
Assert-Plain (Get-Item -LiteralPath $manifest -Force)
$entries = @{}
$bytes = [IO.File]::ReadAllBytes($manifest)
if ($PSBoundParameters.ContainsKey('ManifestSha256')) {
    $buffer = [IO.MemoryStream]::new($bytes, $false)
    try { $digest = (Get-FileHash -InputStream $buffer -Algorithm SHA256).Hash }
    finally { $buffer.Dispose() }
    if ($ManifestSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or $digest -ne $ManifestSha256) { throw 'Untrusted manifest.' }
}
$text = [Text.UTF8Encoding]::new($false, $true).GetString($bytes).TrimStart([char]0xfeff).TrimEnd([char[]]"`r`n")
foreach ($line in ($text -split '\r?\n')) {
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
if ($PublicZip -or $PublicTree) {
    if (Test-Path -LiteralPath (Join-Path $dir 'rules')) { throw 'Private rule directory.' }
    foreach ($path in $files.Keys) {
        if ($path -match '(^|/)(rules/|edition\.(json|sig|pin)$)') { throw 'Private sidecar detected.' }
    }
    # Known manifest resource names appear in UTF-8 metadata, unlike UTF-16 program literals.
    $metadata = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $dir 'BTM.dll')))
    foreach ($marker in 'BTM.LabProfile.json','BTM.HostDemoProfile.json','BTM.Edition.pin','BTM.Close.card','BTM.Life.observers','BTM.Life.close','BTM.Gear.normal','BTM.Gear.alternate','BTM.Shell.card','BTM.Login.routes','BTM.Behavior.notes','BTM.Lumen.facts') {
        if ($metadata.Contains($marker)) { throw 'Private input detected in public package.' }
    }
}
if ($PublicZip) {
    Assert-Plain (Get-Item -LiteralPath $archive -Force)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            if ((($entry.ExternalAttributes -shr 16) -band 0xf000) -eq 0xa000 -or ($entry.ExternalAttributes -band 0x400)) { throw 'Unexpected ZIP link.' }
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
