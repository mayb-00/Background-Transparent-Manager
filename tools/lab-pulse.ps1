# Local-only lab heartbeat. No guest commands, networking, scheduled tasks, or automatic retries.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Run','Review')][string]$Mode,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9_-]{1,48}$')][string]$Trial,
    [ValidateRange(2,266400)][int]$Seconds = 900
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$ci = [Globalization.CultureInfo]::InvariantCulture
$enc = [Text.UTF8Encoding]::new($false, $true)
$dir = [IO.DirectoryInfo]::new($PSScriptRoot)
if ($dir.FullName -notmatch '^[A-Za-z]:\\' -or [IO.DriveInfo]::new($dir.Root.FullName).DriveType -ne 'Fixed') { throw 'Local fixed disk required.' }
for ($parent = $dir; $null -ne $parent; $parent = $parent.Parent) {
    if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Redirected directory.' }
}
$file = [IO.Path]::Combine($dir.FullName, "BTM-Pulse-$Trial.csv")
function Emit([string]$line) {
    $bytes = $enc.GetBytes($line + "`n")
    $stream.Write($bytes, 0, $bytes.Length)
    $stream.Flush($true)
}
if ($Mode -eq 'Run') {
    # The create-new file is also the single-use marker. Truncation never requests a replay.
    $stream = [IO.File]::Open($file, 'CreateNew', 'Write', 'Read')
    try {
        Emit ('pulse1,' + $Seconds.ToString($ci))
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $index = 0
        do {
            $ms = $watch.ElapsedMilliseconds
            $utc = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            Emit ($index.ToString($ci) + ',' + $ms.ToString($ci) + ',' + $utc.ToString($ci))
            $index++
            if ($ms -ge $Seconds * 1000L) { break }
            # No catch-up bursts after a pause. A late sample must stay visible.
            [Threading.Thread]::Sleep(1000)
        } while ($index -le $Seconds + 2)
        Emit ('end,' + $index.ToString($ci))
    } finally { $stream.Dispose() }
}
function Number([string]$raw) {
    if ($raw -cnotmatch '^(0|[1-9][0-9]{0,13})$') { throw 'Invalid number.' }
    return [long]::Parse($raw, $ci)
}
$info = [IO.FileInfo]::new($file)
if (!$info.Exists -or ($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $info.Length -gt 16MB) { throw 'Invalid trial file.' }
$reader = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')
try {
    $length = $reader.Length
    if ($length -gt 16MB) { throw 'Oversize trial file.' }
    $data = [byte[]]::new([int]$length)
    $pos = 0
    while ($pos -lt $length) {
        $n = $reader.Read($data, $pos, [int]$length - $pos)
        if (!$n) { throw 'File changed during review.' }
        $pos += $n
    }
} finally { $reader.Dispose() }
$text = $enc.GetString($data)
if ($text -cmatch '[^0-9a-z,\n]' -or $text -notmatch '^pulse1,([0-9]{1,6})\n') { throw 'Invalid trial header.' }
$duration = Number $Matches[1]
if ($duration -lt 2 -or $duration -gt 266400) { throw 'Duration out of range.' }
$lines = $text.Split("`n")
$sealed = $false
$count = 0
$gaps = 0
$maxGap = 0L
$maxDrift = 0L
$last = 0L
$wall = 0L
$anchor = 0L
for ($i = 1; $i -lt $lines.Length - 1; $i++) {
    $row = $lines[$i]
    if ($sealed -or $row.Length -gt 48) { throw 'Invalid trial boundary.' }
    if ($row -cmatch '^end,([0-9]+)$') {
        if ((Number $Matches[1]) -ne $count -or $count -lt 2 -or $last -lt $duration * 1000L) { throw 'Premature end.' }
        $sealed = $true
        continue
    }
    $fields = $row.Split(',')
    if ($fields.Length -ne 3 -or (Number $fields[0]) -ne $count -or $count -gt $duration + 2) { throw 'Invalid sample sequence.' }
    $now = Number $fields[1]
    $stamp = Number $fields[2]
    if (!$count) {
        $anchor = $stamp - $now
        if ($now -ge 1000) { $gaps++ }
    } else {
        if ($last -ge $duration * 1000L -or $now -le $last) { throw 'Invalid elapsed time.' }
        $gap = [Math]::Max(($now - $last), ($stamp - $wall))
        $maxGap = [Math]::Max($maxGap, $gap)
        $drift = [Math]::Abs($stamp - $anchor - $now)
        $maxDrift = [Math]::Max($maxDrift, $drift)
        if ($gap -ge 4000 -or $stamp -le $wall -or $drift -ge 2000) { $gaps++ }
    }
    $count++
    $last = $now
    $wall = $stamp
}
if ($lines[-1] -ne '') { $sealed = $false }
$status = if (!$sealed) { 'incomplete' } elseif ($gaps -gt 0) { 'interrupted' } else { 'continuous' }
[pscustomobject]@{schema=1;status=$status;plannedSeconds=$duration;samples=$count;elapsedMs=$last;maxGapMs=$maxGap;maxDriftMs=$maxDrift;flaggedSamples=$gaps} | ConvertTo-Json -Compress
if ($status -ne 'continuous') { exit 1 }
