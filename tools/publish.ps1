# Never publish in place over previous private rules. Lab builds embed an approved profile.
param([string]$Dotnet = 'dotnet', [string]$RuleFile, [string]$DirectoryName = 'BTM-M2', [string]$LabProfile)
$ErrorActionPreference = 'Stop'
if ($DirectoryName -notmatch '^[A-Za-z0-9_-]+$') { throw 'Invalid output directory name' }
$root = Split-Path $PSScriptRoot -Parent
$dest = Join-Path $root "artifacts\$DirectoryName"
if (Test-Path -LiteralPath $dest) { throw "Choose a fresh -DirectoryName; $dest already exists." }
if ($RuleFile) { $RuleFile = (Resolve-Path -LiteralPath $RuleFile).Path }
$options = @()
if ($LabProfile) {
    if ($RuleFile) { throw 'Choose either read-only rules or an embedded lab profile.' }
    $file = (Resolve-Path -LiteralPath $LabProfile).Path
    $options = @("-p:LabProfile=$file")
    Write-Host 'LOCAL ONLY: embedded lab profile; do not redistribute.'
}
Push-Location $root
try {
    & $Dotnet test BTM.slnx -c Release
    if ($LASTEXITCODE) { throw 'Unit tests failed' }
    & $Dotnet publish src/BTM.App -c Release -r win-x64 --self-contained true -p:DebugType=None @options -o $dest
    if ($LASTEXITCODE) { throw 'Publish failed' }
    if ($RuleFile) {
        New-Item -ItemType Directory -Path "$dest\rules" | Out-Null
        Copy-Item -LiteralPath $RuleFile -Destination "$dest\rules\app.json"
        Write-Host 'LOCAL ONLY: includes a private rule. Do not redistribute.'
    } elseif (!$LabProfile) {
        Write-Host 'Public build: pass --example to show synthetic data.'
    }
    Write-Host "$dest\BTM.exe"
} finally { Pop-Location }
