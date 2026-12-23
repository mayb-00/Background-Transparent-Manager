# Offline integrity check only. Never invoke, import or parse the contents of the recovery files.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Kit,
    [Parameter(Mandatory)][string]$BaselineSha256,
    [Parameter(Mandatory)][string]$RescueSha256
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$streams = @()
$hash = $null
try {
    if ($BaselineSha256 -cnotmatch '\A[0-9a-fA-F]{64}\z' -or $RescueSha256 -cnotmatch '\A[0-9a-fA-F]{64}\z') { throw 'pin' }
    if ($Kit -notmatch '^[a-zA-Z]:[\\/]' -or $Kit.Substring(2).Contains(':')) { throw 'root' }
    foreach ($segment in ($Kit.Substring(3) -split '[\\/]')) {
        if (!$segment -or $segment.EndsWith('.') -or $segment.EndsWith(' ')) { throw 'segment' }
    }
    $path = [IO.Path]::GetFullPath($Kit)
    $root = [IO.Path]::GetPathRoot($path)
    if ([IO.DriveInfo]::new($root).DriveType -ne [IO.DriveType]::Fixed) { throw 'drive' }
    $cursor = $root
    foreach ($part in $path.Substring($root.Length).Split('\')) {
        if (!$part) { continue }
        $cursor = [IO.Path]::Combine($cursor, $part)
        $attrs = [IO.File]::GetAttributes($cursor)
        if (($attrs -band [IO.FileAttributes]::ReparsePoint) -or !($attrs -band [IO.FileAttributes]::Directory)) { throw 'directory' }
    }
    foreach ($name in 'baseline.json','Rescue.ps1') {
        $file = [IO.Path]::Combine($path, $name)
        $attrs = [IO.File]::GetAttributes($file)
        if ($attrs -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Directory)) { throw 'link' }
        $streams += [IO.File]::Open($file, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        if ($streams[-1].Length -lt 1 -or $streams[-1].Length -gt 16MB) { throw 'size' }
    }
    $hash = [Security.Cryptography.SHA256]::Create()
    $expected = @($BaselineSha256, $RescueSha256)
    for ($i = 0; $i -lt 2; $i++) {
        $digest = [BitConverter]::ToString($hash.ComputeHash($streams[$i])).Replace('-', '')
        if ($digest -ne $expected[$i]) { throw 'digest' }
    }
    $result = 'matched'
} catch { $result = 'unverified' }
finally {
    if ($null -ne $hash) { $hash.Dispose() }
    foreach ($stream in $streams) { $stream.Dispose() }
}
Write-Output $result
if ($result -ne 'matched') { exit 1 }
exit 0
