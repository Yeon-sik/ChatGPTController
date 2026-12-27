#requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$AutoStart,
    [switch]$DisableAutoStart,
    [switch]$RotatePassword,
    [switch]$NoShortcut,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'YeonsikPresence\ExperimentApp')
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ExperimentApp.ps1')
if ($AutoStart -and $DisableAutoStart) { throw 'Choose only one startup option.' }
$InstallDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallDir)
$desktopExe = Join-Path $InstallDir 'YeonsikPresence.exe'
$serverExe = Join-Path $InstallDir 'ExperimentController.exe'
foreach ($process in (Get-Process -Name YeonsikPresence,ExperimentController -ErrorAction SilentlyContinue)) {
    if ($process.Path -in $desktopExe,$serverExe) {
        throw "Close $($process.Path) before updating. The installer does not stop running work."
    }
}

# Preserve older launchers and user-defined shortcuts, including ones with startup arguments.
function Install-ControllerShortcut([string]$Desktop, [string]$Executable) {
    $shell = New-Object -ComObject WScript.Shell
    for ($index = 1; $index -le 100; $index++) {
        $name = if ($index -eq 1) { 'GPT Controller.lnk' } else { "GPT Controller ($index).lnk" }
        $path = Join-Path $Desktop $name
        $link = $shell.CreateShortcut($path)
        if (Test-Path -LiteralPath $path) {
            if ($link.TargetPath -eq $Executable -and !$link.Arguments) { return $path }
            continue
        }
        $link.TargetPath = $Executable
        $link.WorkingDirectory = Split-Path -Parent $Executable
        $link.Save()
        return $path
    }
    throw 'Cannot find a free shortcut name.'
}

$bundle = Join-Path $PSScriptRoot '..\app'
if (Test-Path -LiteralPath $bundle -PathType Container) {
    Assert-ExperimentApp -AppDir $bundle
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Get-ChildItem -LiteralPath $bundle -Force | Copy-Item -Destination $InstallDir -Recurse -Force
} else {
    Publish-ExperimentApp -AppDir $InstallDir
}
Assert-ExperimentApp -AppDir $InstallDir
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
if (!$NoShortcut) {
    $shortcut = Install-ControllerShortcut ([Environment]::GetFolderPath('DesktopDirectory')) $desktopExe
    Write-Host "Shortcut: $shortcut"
}
Write-Host "Installed at $InstallDir"
Write-Host "Config: $envFile"
Write-Host "Open controller: & '$desktopExe'"
Write-Host "Start only the server: & '$launcher'"
Write-Host "View local password: & '$launcher' -ShowPassword"
