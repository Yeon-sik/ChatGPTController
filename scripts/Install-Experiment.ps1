#requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$AutoStart,
    [switch]$DisableAutoStart,
    [switch]$RotatePassword,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'YeonsikPresence\ExperimentApp')
)
$ErrorActionPreference = 'Stop'
if ($AutoStart -and $DisableAutoStart) { throw 'Choose only one startup option.' }
$project = Join-Path $PSScriptRoot '..\ExperimentController\ExperimentController.csproj'
$bundle = Join-Path $PSScriptRoot '..\app'
if (Test-Path -LiteralPath (Join-Path $bundle 'ExperimentController.exe')) {
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Get-ChildItem -LiteralPath $bundle -Force | Copy-Item -Destination $InstallDir -Recurse -Force
} else {
    dotnet publish $project --configuration Release --no-self-contained -o $InstallDir
    if ($LASTEXITCODE) { throw 'Publish failed. Stop any running copy and check the .NET SDK.' }
}
$base = Join-Path $env:LOCALAPPDATA 'YeonsikPresence\Experiments'
New-Item -ItemType Directory -Path $base -Force | Out-Null
$secret = Join-Path $base 'admin.dpapi'
if ($RotatePassword -or !(Test-Path -LiteralPath $secret)) {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    ConvertTo-SecureString -String ([Convert]::ToBase64String($bytes)) -AsPlainText -Force |
        ConvertFrom-SecureString | Set-Content -LiteralPath $secret -Encoding Ascii
}
$envFile = Join-Path $base 'controller.env'
if (!(Test-Path -LiteralPath $envFile)) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\.env.example') -Destination $envFile
}
$launcher = Join-Path $InstallDir 'Start-Experiment.ps1'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Start-Experiment.ps1') -Destination $launcher -Force
$startup = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ($AutoStart) {
    $shellPath = (Get-Process -Id $PID).Path
    $command = '"' + $shellPath + '" -NoProfile -WindowStyle Hidden -File "' + $launcher + '"'
    New-ItemProperty -Path $startup -Name 'GPTExperiment' -Value $command -PropertyType String -Force | Out-Null
}
if ($DisableAutoStart) { Remove-ItemProperty -Path $startup -Name 'GPTExperiment' -ErrorAction SilentlyContinue }
Write-Host "Installed at $InstallDir"
Write-Host "Config: $envFile"
Write-Host "Run: & '$launcher'"
Write-Host "View local password: & '$launcher' -ShowPassword"
