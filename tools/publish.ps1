# One fresh build tree per package. A private app, its intermediate files and
# its manifest stay under ignored artifacts/. Never publish over an active app.
[CmdletBinding()]
param(
    [string]$Dotnet = 'dotnet',
    [string]$DirectoryName = 'BTM-Desktop',
    [string]$RuleFile,
    [string]$LabProfile,
    [string]$HostDemoProfile,
    [string]$OfflineSource,
    [switch]$PublicZip
)
$ErrorActionPreference = 'Stop'
if ($DirectoryName -notmatch '^[A-Za-z0-9_-][A-Za-z0-9_.-]*[A-Za-z0-9_-]$') { throw 'Use a new simple output directory name.' }
$inputs = @($RuleFile, $LabProfile, $HostDemoProfile) | Where-Object { $_ }
if (@($inputs).Count -gt 1) { throw 'Choose only one private input.' }
if ($PublicZip -and $inputs) { throw 'Only an unconfigured public build may be archived.' }
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts'
$dest = Join-Path $out $DirectoryName
$work = Join-Path $out "$DirectoryName-build"
$manifest = Join-Path $out "$DirectoryName.sha256"
$archive = Join-Path $out "$DirectoryName.zip"
foreach ($path in @($dest, $work, $manifest, $archive)) {
    if (Test-Path -LiteralPath $path) { throw "Output already exists: $path" }
}
$source = @()
if ($OfflineSource) {
    $source = @('--source', (Resolve-Path -LiteralPath $OfflineSource).Path, '-p:NuGetAudit=false')
}
$privateProperties = @('LabProfile','HostDemoProfile','EditionPin','CloseCard','CloseGear','ShellCard','LoginRoutes','LifeObservers','LifeClose','BehaviorNotes','LumenFacts')
$empty = @($privateProperties | ForEach-Object { "-p:${_}=" })
$options = $empty
if ($RuleFile) { $RuleFile = (Resolve-Path -LiteralPath $RuleFile).Path }
foreach ($property in @('LabProfile','HostDemoProfile')) {
    $value = Get-Variable -Name $property -ValueOnly
    if ($value) {
        $file = (Resolve-Path -LiteralPath $value).Path
        if ($file -match '[;,\r\n]') { throw 'Unsupported profile path.' }
        $options = @($empty | Where-Object { $_ -ne "-p:${property}=" }) + @("-p:${property}=$file")
    }
}
if ($inputs) { Write-Host 'LOCAL ONLY: this build contains private data. Never redistribute.' }
Push-Location $root
try {
    & $Dotnet restore BTM.slnx @source @empty
    if ($LASTEXITCODE) { throw 'Restore failed' }
    & $Dotnet test BTM.slnx -c Release --no-restore @empty
    if ($LASTEXITCODE) { throw 'Unit tests failed' }
    & $Dotnet publish src/BTM.App -c Release -r win-x64 --self-contained true --artifacts-path $work -p:DebugType=None @source @options -o $dest
    if ($LASTEXITCODE) { throw 'Publish failed' }
    if ($RuleFile) {
        New-Item -ItemType Directory -Path "$dest\rules" | Out-Null
        Copy-Item -LiteralPath $RuleFile -Destination "$dest\rules\app.json"
    }
    Copy-Item -LiteralPath 'docs/usage.md' -Destination "$dest\README.txt"
    Copy-Item -LiteralPath 'LICENSE' -Destination $dest
    if (Get-ChildItem -LiteralPath $dest -Recurse -File | Where-Object { $_.Name -like 'BTM.DownloadBridge*' -or $_.Name -in 'observer.mjs','native-session.mjs','manifest.json' }) {
        throw 'Experimental adapter must not ship in the desktop package.'
    }
    $exe = Join-Path $dest 'BTM.exe'
    # WinExe does not wait for its child unless PowerShell pipes its output.
    $sample = & $exe --report --example | Out-String
    if ($LASTEXITCODE -or ($sample | ConvertFrom-Json).Example -ne $true) { throw 'Packaged sample did not run.' }
    if (!$inputs) {
        $example = Join-Path $dest 'samples\example.json'
        $check = & $exe --check-rule $example | Out-String
        if ($LASTEXITCODE -or ($check | ConvertFrom-Json).valid -ne $true) { throw 'Packaged rule validation failed.' }
        $comparison = & $exe --compare-rules $example $example | Out-String
        if ($LASTEXITCODE -or ($comparison | ConvertFrom-Json).changes.Count -ne 0) { throw 'Packaged rule comparison failed.' }
    }
    $lines = Get-ChildItem -LiteralPath $dest -File -Recurse | Sort-Object FullName | ForEach-Object {
        $relative = $_.FullName.Substring($dest.Length + 1).Replace('\','/')
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $relative
    }
    [IO.File]::WriteAllLines($manifest, [string[]]$lines, [Text.UTF8Encoding]::new($false))
    if (!$inputs) {
        & (Join-Path $PSScriptRoot 'verify-package.ps1') -DirectoryName $DirectoryName -PublicTree
    }
    if ($PublicZip) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($dest, $archive)
    }
    & (Join-Path $PSScriptRoot 'verify-package.ps1') -DirectoryName $DirectoryName -PublicZip:$PublicZip
    if ($PublicZip) {
        Write-Host ('Public ZIP SHA256: ' + (Get-FileHash -LiteralPath $archive).Hash)
        Write-Host ('Public manifest SHA256: ' + (Get-FileHash -LiteralPath $manifest).Hash)
    }
    Write-Host "Ready: $exe"
} finally { Pop-Location }
