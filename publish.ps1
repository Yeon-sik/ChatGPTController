$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'YeonsikPresence\YeonsikPresence.csproj'
$dist = Join-Path $PSScriptRoot 'dist'
if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist | Out-Null
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $dist
$exe = Join-Path $dist 'YeonsikPresence.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Publish completed but YeonsikPresence.exe was not found." }
Write-Host "Publish succeeded: $exe"
