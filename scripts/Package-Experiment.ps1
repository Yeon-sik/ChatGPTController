#requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ExperimentApp.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dist = Join-Path $root 'dist'
$stage = Join-Path (Join-Path $root '.test-output') ('package-' + [Guid]::NewGuid().ToString('N'))
$bin = Join-Path $stage 'app'
$docs = Join-Path $stage 'docs'
$scripts = Join-Path $stage 'scripts'
New-Item -Path $dist,$bin,$docs,$scripts -ItemType Directory -Force | Out-Null
Publish-ExperimentApp -AppDir $bin
Assert-ExperimentApp -AppDir $bin
foreach ($file in 'ExperimentApp.ps1','Install-Experiment.ps1','Start-Experiment.ps1') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $scripts
}
Copy-Item -LiteralPath (Join-Path $root '.env.example') -Destination $stage
Get-ChildItem -LiteralPath (Join-Path $root 'docs') -Filter 'experiment*.md' | Copy-Item -Destination $docs
$target = Join-Path $dist 'GPT-Controller-win-x64.zip'
if (Test-Path -LiteralPath $target) {
    $target = Join-Path $dist ('GPT-Controller-win-x64-' + (Get-Date -Format yyyyMMdd-HHmmss) + '.zip')
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $target, [IO.Compression.CompressionLevel]::Fastest, $false)
$zip = [IO.Compression.ZipFile]::OpenRead($target)
try {
    $names = $zip.Entries.FullName -replace '\\','/'
    foreach ($required in 'app/ExperimentController.exe','app/YeonsikPresence.exe','app/wwwroot/index.html',
        'app/WebView2Loader.dll','scripts/ExperimentApp.ps1','scripts/Install-Experiment.ps1',
        'scripts/Start-Experiment.ps1','.env.example') {
        if ($required -notin $names) { throw "Missing bundle file: $required" }
    }
    if ($names -match '(\.dpapi|\.sqlite|\.log|controller\.env)$') { throw 'Unexpected private data.' }
} finally { $zip.Dispose() }
Write-Host "Bundle: $target"
Write-Host "Stage: $stage"
