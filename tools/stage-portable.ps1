# Public ZIP only. Creates a new sibling installation, never runs its contents or replaces an existing folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][string]$ZipSha256,
    [Parameter(Mandatory)][string]$ManifestSha256,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Assert-Location([string]$path) {
    if ($path -notmatch '^[A-Za-z]:[\\/]' -or $path.Substring(2).Contains(':')) { throw 'Absolute local path required.' }
    foreach ($part in ($path.Substring(3) -split '[\\/]')) {
        if (!$part -or $part.EndsWith('.') -or $part.EndsWith(' ')) { throw 'Invalid segment.' }
    }
    $full = [IO.Path]::GetFullPath($path)
    if ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($full)).DriveType -ne [IO.DriveType]::Fixed) { throw 'Fixed drive required.' }
    for ($p = [IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($full)); $p; $p = $p.Parent) {
        if (!$p.Exists -or ($p.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid parent.' }
    }
    return $full
}
function Check-Digest($stream, [string]$pin) {
    if ($pin -cnotmatch '\A[0-9a-fA-F]{64}\z' -or (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $pin) { throw 'Untrusted input.' }
    $stream.Position = 0
}
$source = Assert-Location $Archive
$target = Assert-Location $Destination
if ([IO.Path]::GetExtension($source) -ne '.zip' -or (Test-Path -LiteralPath $target)) { throw 'Need a ZIP and an unused destination.' }
$manifest = [IO.Path]::ChangeExtension($source, '.sha256')
foreach ($item in $source,$manifest) {
    if ([IO.File]::GetAttributes($item) -band ([IO.FileAttributes]::Directory -bor [IO.FileAttributes]::ReparsePoint)) { throw 'Expected ordinary files.' }
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$inputZip = $null; $list = $null; $zip = $null
try {
    $inputZip = [IO.File]::OpenRead($source)
    $list = [IO.File]::OpenRead($manifest)
    if ($inputZip.Length -gt 512MB -or $list.Length -gt 1MB) { throw 'Inputs exceed limits.' }
    Check-Digest $inputZip $ZipSha256
    Check-Digest $list $ManifestSha256
    $zip = [IO.Compression.ZipArchive]::new($inputZip, [IO.Compression.ZipArchiveMode]::Read, $true)
    $seen = @{}; [long]$size = 0
    foreach ($entry in $zip.Entries) {
        $name = $entry.FullName.Replace('\','/')
        if ($name.Length -gt 180 -or $seen.ContainsKey($name) -or $seen.Count -ge 2048 -or $name -match '^rules/' -or
            ($entry.ExternalAttributes -band 0x410) -or ((($entry.ExternalAttributes -shr 16) -band 0xf000) -notin 0,0x8000)) { throw 'Invalid ZIP entry.' }
        foreach ($part in $name.Split('/')) {
            if ($part -cnotmatch '\A[A-Za-z0-9_+-][A-Za-z0-9_.+-]*\z' -or $part.EndsWith('.') -or
                $part -match '^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)') { throw 'Unexpected package path.' }
        }
        $size += $entry.Length
        if ($size -gt 1GB) { throw 'Expanded package exceeds limit.' }
        $seen[$name] = $true
    }
    if (!$seen.ContainsKey('BTM.dll')) { throw 'Missing application.' }
    $scratch = [IO.Path]::Combine([IO.Path]::GetDirectoryName($target), 'BTM-pending-' + [guid]::NewGuid().ToString('N'))
    $app = [IO.Path]::Combine($scratch, 'App')
    [void][IO.Directory]::CreateDirectory($app)
    $out = [IO.File]::Open("$app.sha256", 'CreateNew', 'Write', 'None')
    try { $list.CopyTo($out) } finally { $out.Dispose() }
    foreach ($entry in $zip.Entries) {
        $file = [IO.Path]::Combine($app, $entry.FullName.Replace('/','\'))
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $file, $false)
    }
    if ([Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes("$app\BTM.dll")).Contains('BTM.LabProfile.json')) { throw 'Private build rejected.' }
    & (Join-Path $PSScriptRoot 'verify-package.ps1') -PackageRoot $scratch -DirectoryName App -ManifestSha256 $ManifestSha256
    [IO.Directory]::Move($scratch, $target)
    Write-Host 'Verified new portable directory. No app launched or system settings changed.'
} finally {
    if ($zip) { $zip.Dispose() }
    if ($list) { $list.Dispose() }
    if ($inputZip) { $inputZip.Dispose() }
}
