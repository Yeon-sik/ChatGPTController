#requires -Version 5.1
[CmdletBinding()]
param([switch]$ShowPassword, [switch]$StopServer, [string]$InstallDir = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$base = Join-Path $env:LOCALAPPDATA 'YeonsikPresence\Experiments'
$secret = Join-Path $base 'admin.dpapi'
if (!(Test-Path -LiteralPath $secret)) { throw 'Run Install-Experiment.ps1 under this Windows account first.' }
$encrypted = Get-Content -LiteralPath $secret | ConvertTo-SecureString
$credential = New-Object System.Management.Automation.PSCredential('admin', $encrypted)
if ($ShowPassword) {
    Write-Host $credential.GetNetworkCredential().Password
    return
}
$exe = Join-Path $InstallDir 'ExperimentController.exe'
if (!(Test-Path -LiteralPath $exe)) { $exe = Join-Path $env:LOCALAPPDATA 'YeonsikPresence\ExperimentApp\ExperimentController.exe' }
if (!(Test-Path -LiteralPath $exe)) { throw 'Application missing. Run Install-Experiment.ps1.' }
$info = New-Object System.Diagnostics.ProcessStartInfo
$info.FileName = $exe
$info.WorkingDirectory = Split-Path -Parent $exe
$info.UseShellExecute = $false
foreach ($key in @($info.EnvironmentVariables.Keys)) {
    if ($key -like 'EXP_*') { $info.EnvironmentVariables.Remove($key) }
}
foreach ($line in Get-Content -LiteralPath (Join-Path $base 'controller.env') -Encoding UTF8) {
    if ($line -match '^\s*(#|$)') { continue }
    if ($line -notmatch '^(EXP_[A-Z_]+)=(.*)$') { throw 'Invalid controller.env entry. Expected EXP_NAME=value.' }
    if ($Matches[2].Trim()) { $info.EnvironmentVariables[$Matches[1]] = $Matches[2].Trim() }
}
if ($StopServer) {
    $port = $info.EnvironmentVariables['EXP_PORT']
    if (!$port) { $port = '5138' }
    $signal = [Threading.EventWaitHandle]::OpenExisting("Local\GPTController-Stop-$port")
    try { $null = $signal.Set() } finally { $signal.Dispose() }
    Write-Host 'Shutdown requested. Wait for the controller to exit before updating.'
    return
}
$info.EnvironmentVariables['EXP_ADMIN_PASSWORD'] = $credential.GetNetworkCredential().Password
$process = [System.Diagnostics.Process]::Start($info)
$info.EnvironmentVariables.Clear()
$process.WaitForExit()
if ($process.ExitCode -ne 0) {
    Add-Content -LiteralPath (Join-Path $base 'startup.log') -Value ("{0:o} exit {1}" -f [DateTimeOffset]::Now, $process.ExitCode)
    throw 'Controller exited abnormally. Check configuration and other running instances.'
}
