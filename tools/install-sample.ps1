# Local offline lab only. No installation, application launch, network or settings changes.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('synthetic','guest')][string]$Kind,
    [Parameter(Mandatory)][ValidatePattern('\A[a-zA-Z0-9_-]{1,40}\z')][string]$Trial,
    [Parameter(Mandatory)][ValidateSet('before','installed','opened','exited','login')][string]$Stage,
    [string]$ProgramRoot,
    [switch]$IsolatedGuest
)
$ErrorActionPreference='Stop'
$WarningPreference='SilentlyContinue'
$ProgressPreference='SilentlyContinue'
Set-StrictMode -Version Latest
$Kind=$Kind.ToLowerInvariant();$Stage=$Stage.ToLowerInvariant()
if (($Kind -eq 'guest') -ne $IsolatedGuest.IsPresent) { throw 'Explicit isolated guest confirmation required.' }
if ($Kind -eq 'synthetic' -and $ProgramRoot) { throw 'Fixture uses a fixed local folder.' }
$base=[IO.DirectoryInfo]::new($PSScriptRoot)
function LocalPath([IO.DirectoryInfo]$dir) {
    if ($dir.FullName -notmatch '^[A-Za-z]:\\' -or [IO.DriveInfo]::new($dir.Root.FullName).DriveType -ne 'Fixed') { throw 'Local fixed drive required.' }
    for ($p=$dir;$null -ne $p;$p=$p.Parent) {
        if (!$p.Exists -or ($p.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Directory unavailable or redirected.' }
    }
}
LocalPath $base
if ($Kind -eq 'synthetic') { $ProgramRoot=[IO.Path]::Combine($base.FullName,'sample-program') }
elseif ($ProgramRoot) {
    if ($ProgramRoot -notmatch '^[A-Za-z]:\\[^:]+$' -or [IO.Path]::GetFullPath($ProgramRoot) -cne $ProgramRoot -or
        $ProgramRoot.EndsWith('\') -or $ProgramRoot -match '[. ](\\|$)') { throw 'Use one canonical application folder.' }
    $roots=@($env:ProgramFiles,${env:ProgramFiles(x86)})
    if (!($roots | Where-Object { $_ -and $ProgramRoot.StartsWith($_+'\',[StringComparison]::OrdinalIgnoreCase) })) { throw 'Outside Program Files.' }
}
$utf=[Text.UTF8Encoding]::new($false,$true)
$prefix=[IO.Path]::Combine($base.FullName,"sample-$Trial")
$file="$prefix-$Stage.jsonl"
$keyFile="$prefix.key"
# Serialize reservations. A stage in progress holds its evidence file exclusively.
$gate=[IO.File]::Open("$prefix.lock",'OpenOrCreate','ReadWrite','None')
try {
    $sequence=@('before','installed','opened','exited','login')
    $position=[array]::IndexOf($sequence,$Stage)
    foreach ($index in 0..4) {
        $prior=[IO.FileInfo]::new("$prefix-$($sequence[$index]).jsonl")
        if ($index -lt $position) {
            if (!$prior.Exists -or $prior.Length -lt 2 -or $prior.Length -gt 4MB -or
                ($prior.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Previous stage unavailable.' }
            $stream=$prior.OpenRead()
            try {
                $stream.Position=$stream.Length-1
                if ($stream.ReadByte() -ne 10) { throw 'Incomplete previous stage.' }
            } finally { $stream.Dispose() }
        } elseif ($prior.Exists) { throw 'Trial already used.' }
    }
    $dest=[IO.File]::Open($file,'CreateNew','ReadWrite','None')
} finally { $gate.Dispose() }
try {
    if ($Stage -eq 'before') {
        $key=[byte[]]::new(32)
        $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($key) } finally { $rng.Dispose() }
        $out=[IO.File]::Open($keyFile,'CreateNew','Write','None')
        try { $out.Write($key,0,32);$out.Flush($true) } finally { $out.Dispose() }
    }
    $fi=[IO.FileInfo]::new($keyFile)
    if (!$fi.Exists -or $fi.Length -ne 32 -or ($fi.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid scope.' }
    $mac=[Security.Cryptography.HMACSHA256]::new([IO.File]::ReadAllBytes($keyFile))
    function Tag([string[]]$parts) {
        $text=ConvertTo-Json -InputObject $parts -Compress
        [BitConverter]::ToString($mac.ComputeHash($utf.GetBytes($text))).Replace('-','').ToLowerInvariant()
    }
    $hash=[Security.Cryptography.SHA256]::Create()
    try { $version=[BitConverter]::ToString($hash.ComputeHash([IO.File]::ReadAllBytes($PSCommandPath))) } finally { $hash.Dispose() }
    $bounds=@('scope',$Trial,$Kind,$version,[string]$ProgramRoot)
    if ($Kind -eq 'guest') {
        $identity=[Security.Principal.WindowsIdentity]::GetCurrent()
        try {
            $admin=[Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
            if ($admin -or ![Environment]::Is64BitProcess) { throw 'Use non-elevated x64 PowerShell.' }
            $bounds+=$identity.User.Value
        } finally { $identity.Dispose() }
    }
    $scope=Tag $bounds
    function Record([string[]]$id,[string[]]$state) {
        if ($map.Count -ge 4096) { throw 'Category limit.' }
        $k=Tag (@('key',$category)+$id)
        if ($map.ContainsKey($k)) { throw 'Ambiguous identity.' }
        $map.Add($k,(Tag (@('state',$k)+$state)))
    }
    function ProgramFilesOnly {
        if (!$ProgramRoot) { throw 'No scope.' }
        $root=[IO.DirectoryInfo]::new($ProgramRoot)
        LocalPath $root.Parent
        if (!$root.Exists) {
            if ($root.Parent.GetFileSystemInfos($root.Name).Count -ne 0) { throw 'Unavailable.' }
            return
        }
        LocalPath $root
        $queue=[Collections.Generic.Queue[IO.DirectoryInfo]]::new();$queue.Enqueue($root)
        $entries=0
        while ($queue.Count) {
            $folder=$queue.Dequeue();LocalPath $folder
            foreach ($item in $folder.EnumerateFileSystemInfos()) {
                $entries++
                if ($entries -gt 8192 -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Partial directory.' }
                if ($item -is [IO.DirectoryInfo]) { $queue.Enqueue($item);continue }
                if ($item.Extension -in @('.exe','.dll')) {
                    Record @($item.FullName.Substring($root.FullName.Length).ToUpperInvariant()) @($item.Length,$item.LastWriteTimeUtc.Ticks)
                }
            }
        }
    }
    function RegistryItems {
        foreach ($hive in @('CurrentUser','LocalMachine')) {
            foreach ($view in @('Registry64','Registry32')) {
                if ($hive -eq 'CurrentUser' -and $view -eq 'Registry32') { continue }
                $registry=[Microsoft.Win32.RegistryKey]::OpenBaseKey($hive,$view)
                try {
                    $folders=if ($category -eq 'apps') { @('Uninstall') } else { @('Run','RunOnce') }
                    foreach ($leaf in $folders) {
                        $sub=$registry.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\'+$leaf)
                        if (!$sub) { continue }
                        try {
                            if ($category -eq 'apps') {
                                foreach ($name in $sub.GetSubKeyNames()) {
                                    $app=$sub.OpenSubKey($name)
                                    if (!$app) { throw 'Registration changed.' }
                                    try {
                                        $values=foreach ($v in @('DisplayName','DisplayVersion','Publisher')) {
                                            $val=$app.GetValue($v,'',[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                                            if ($val -isnot [string]) { throw 'Unknown metadata.' }
                                            $val
                                        }
                                        Record @($hive,$view,$leaf,$name.ToUpperInvariant()) $values
                                    } finally { $app.Dispose() }
                                }
                            } else {
                                foreach ($name in $sub.GetValueNames()) {
                                    Record @($hive,$view,$leaf,$name.ToUpperInvariant()) @($sub.GetValueKind($name).ToString())
                                }
                            }
                        } finally { $sub.Dispose() }
                    }
                } finally { $registry.Dispose() }
            }
        }
    }
    function Inventory([string]$category) {
        $map=@{}
        if ($category -eq 'files') { ProgramFilesOnly }
        elseif ($Kind -eq 'synthetic') {
            Record @('control') @('fixed')
            if ($Stage -ne 'before' -and $category -in @('apps','run','services')) { Record @('fixture') @('added') }
            if ($Stage -in @('opened','exited') -and $category -eq 'tasks') { Record @('late') @('enabled') }
        } else {
            switch ($category) {
                'apps' { RegistryItems }
                'run' { RegistryItems }
                'packages' {
                    Get-AppxPackage -ErrorAction Stop | ForEach-Object {
                        Record @($_.PackageFullName.ToUpperInvariant()) @('registered')
                    }
                }
                'services' {
                    Get-CimInstance Win32_Service -Property Name,StartMode -OperationTimeoutSec 15 -ErrorAction Stop | ForEach-Object {
                        Record @($_.Name.ToUpperInvariant()) @($_.StartMode)
                    }
                }
                'tasks' {
                    Get-CimInstance -Namespace 'root/Microsoft/Windows/TaskScheduler' -ClassName MSFT_ScheduledTask `
                        -Property TaskPath,TaskName,State -OperationTimeoutSec 15 -ErrorAction Stop | ForEach-Object {
                        if ($_.State -notin @(1,2,3,4)) { throw 'Unknown task state.' }
                        Record @($_.TaskPath.ToUpperInvariant(),$_.TaskName.ToUpperInvariant()) @($_.State -ne 1)
                    }
                }
                'startup' {
                    foreach ($place in @('Startup','CommonStartup')) {
                        $folder=[IO.DirectoryInfo]::new([Environment]::GetFolderPath($place));LocalPath $folder
                        foreach ($item in $folder.EnumerateFiles()) {
                            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Redirected entry.' }
                            Record @($place,$item.Name.ToUpperInvariant()) @($item.Length,$item.LastWriteTimeUtc.Ticks)
                        }
                    }
                }
            }
        }
        return $map
    }
    $items=[ordered]@{};$partial=$false
    foreach ($category in @('apps','packages','services','tasks','run','startup','files')) {
        try {
            $a=Inventory $category;$b=Inventory $category
            if ($a.Count -ne $b.Count) { throw 'Unstable count.' }
            $rows=[Collections.Generic.List[object]]::new()
            foreach ($k in $a.Keys) {
                if ($a[$k] -cne $b[$k]) { throw 'Changed during collection.' }
                $rows.Add(@($k,$a[$k]))
            }
            $items[$category]=$rows.ToArray()
        } catch { $items[$category]=$null;$partial=$true }
    }
    $record=[ordered]@{schema=1;scope=$scope;kind=$Kind;stage=$Stage;items=$items}
    $bytes=$utf.GetBytes((ConvertTo-Json -InputObject $record -Compress -Depth 6)+"`n")
    if ($bytes.Length -gt 4MB) { throw 'Oversize snapshot.' }
    $dest.Write($bytes,0,$bytes.Length);$dest.Flush($true)
    $dest.Position=0
    $readback=[byte[]]::new($bytes.Length)
    if ($dest.Length -ne $bytes.Length -or $dest.Read($readback,0,$bytes.Length) -ne $bytes.Length -or
        [Convert]::ToBase64String($readback) -cne [Convert]::ToBase64String($bytes)) { throw 'Readback mismatch.' }
} finally { $dest.Dispose(); if (Test-Path variable:mac) { $mac.Dispose() } }
if ($partial) { exit 1 }
