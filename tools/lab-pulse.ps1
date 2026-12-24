# Local-only lab heartbeat. No guest commands, networking, scheduled tasks, or automatic retries.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Run','Review','Pair')][string]$Mode,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9_-]{1,48}$')][string]$Trial,
    [ValidateRange(2,266400)][int]$Seconds = 900,
    [ValidateRange(2,266400)][int]$OverlapSeconds = 900,
    [ValidateSet('Timing','BeforeBoot','WhileRunning')][string]$Profile = 'Timing'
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
if ($Mode -ne 'Run' -and $PSBoundParameters.ContainsKey('Profile')) { throw 'Profile comes from the evidence.' }
if ($Mode -eq 'Run') {
    $recordMemory = $Profile -ne 'Timing'
    if ($recordMemory) {
        Add-Type -AssemblyName Microsoft.VisualBasic
        $computer = New-Object Microsoft.VisualBasic.Devices.ComputerInfo
        $tag = if ($Profile -eq 'BeforeBoot') { 'before' } else { 'during' }
    }
    # The create-new file is also the single-use marker. Truncation never requests a replay.
    $stream = [IO.File]::Open($file, 'CreateNew', 'Write', 'Read')
    try {
        if ($recordMemory) { Emit ('pulse2,' + $Seconds.ToString($ci) + ',' + $tag) }
        else { Emit ('pulse1,' + $Seconds.ToString($ci)) }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $index = 0
        do {
            $ms = $watch.ElapsedMilliseconds
            $utc = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            $row = $index.ToString($ci) + ',' + $ms.ToString($ci) + ',' + $utc.ToString($ci)
            if ($recordMemory) {
                $available = [long][Math]::Floor($computer.AvailablePhysicalMemory / 1MB)
                $row += ',' + $available.ToString($ci)
            }
            Emit $row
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
function Read-Pulse([string]$file) {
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
if ($text -cmatch '[^0-9a-z,\n]') { throw 'Invalid trial header.' }
$tag = 'timing'
if ($text -cmatch '^pulse2,([0-9]{1,6}),(before|during)\n') {
    $tag = $Matches[2]
    $duration = Number $Matches[1]
} elseif ($text -cmatch '^pulse1,([0-9]{1,6})\n') {
    $duration = Number $Matches[1]
} else { throw 'Invalid trial header.' }
$width = if ($tag -eq 'timing') { 3 } else { 4 }
$threshold = if ($tag -eq 'before') { 8192L } else { 3072L }
$minimum = [long]::MaxValue
$maximum = 0L
$below = 0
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
$firstStamp = 0L
$firstElapsed = 0L
for ($i = 1; $i -lt $lines.Length - 1; $i++) {
    $row = $lines[$i]
    if ($sealed -or $row.Length -gt 48) { throw 'Invalid trial boundary.' }
    if ($row -cmatch '^end,([0-9]+)$') {
        if ((Number $Matches[1]) -ne $count -or $count -lt 2 -or $last -lt $duration * 1000L) { throw 'Premature end.' }
        $sealed = $true
        continue
    }
    $fields = $row.Split(',')
    if ($fields.Length -ne $width -or (Number $fields[0]) -ne $count -or $count -gt $duration + 2) { throw 'Invalid sample sequence.' }
    if ($width -eq 4) {
        $available = Number $fields[3]
        if ($available -gt 99999999) { throw 'Invalid memory sample.' }
        $minimum = [Math]::Min($minimum, $available)
        $maximum = [Math]::Max($maximum, $available)
        if ($available -lt $threshold) { $below++ }
    }
    $now = Number $fields[1]
    $stamp = Number $fields[2]
    if (!$count) {
        $firstStamp = $stamp
        $firstElapsed = $now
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
$report = [pscustomobject]@{schema=1;status=$status;plannedSeconds=$duration;samples=$count;elapsedMs=$last;maxGapMs=$maxGap;maxDriftMs=$maxDrift;flaggedSamples=$gaps}
if ($width -eq 4) {
    $decision = if ($status -ne 'continuous' -or ($last-$firstElapsed) -lt 120000) { 'insufficient' }
                elseif ($below) { 'defer' } else { 'headroom-observed' }
    if (!$count) { $minimum = $null; $maximum = $null }
    $report.schema = 2
    $report | Add-Member -NotePropertyName memory -NotePropertyValue ([pscustomobject]@{
        role=$tag;decision=$decision;thresholdMiB=$threshold;minMiB=$minimum;maxMiB=$maximum;below=$below
    })
}
[pscustomobject]@{Report=$report;First=$firstStamp;Last=$wall;Span=($last-$firstElapsed);Raw=$data;Tag=$tag}
}
if ($Mode -ne 'Pair') {
    $single = Read-Pulse $file
    $single.Report | ConvertTo-Json -Compress
    if ($single.Report.status -ne 'continuous' -or
        ($single.Tag -ne 'timing' -and $single.Report.memory.decision -ne 'headroom-observed')) { exit 1 }
    exit 0
}
# Review two collected files, never load or execute scripts from either evidence directory.
function Read-Side([string]$side) {
    $folder = [IO.DirectoryInfo]::new([IO.Path]::Combine($dir.FullName, $side))
    if (!$folder.Exists -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid evidence directory.' }
    Read-Pulse ([IO.Path]::Combine($folder.FullName, [IO.Path]::GetFileName($file)))
}
$left = Read-Side 'host'
$right = Read-Side 'guest'
$overlap = 0L
if ($left.Report.status -ne 'continuous' -or $right.Report.status -ne 'continuous') {
    $result = 'invalid-side'
} elseif ($left.Tag -eq 'before' -or $right.Tag -ne 'timing') {
    $result = 'profile-mismatch'
} elseif ($left.Tag -eq 'during' -and $left.Report.memory.decision -ne 'headroom-observed') {
    $result = 'review-memory'
} elseif ([Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($left.Raw, $right.Raw)) {
    $result = 'duplicate'
} else {
    $start = [Math]::Max([long]$left.First, [long]$right.First)
    $finish = [Math]::Min([long]$left.Last, [long]$right.Last)
    $overlap = [Math]::Max(0L, [Math]::Min(($finish-$start), [Math]::Min([long]$left.Span, [long]$right.Span)))
    $result = if ($overlap -ge 1000L * $OverlapSeconds) { 'window-covered' } else { 'short-window' }
}
[pscustomobject]@{schema=1;status=$result;overlapMs=$overlap;requiredSeconds=$OverlapSeconds;host=$left.Report;guest=$right.Report} | ConvertTo-Json -Compress -Depth 3
if ($result -ne 'window-covered') { exit 1 }
