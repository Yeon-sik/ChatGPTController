$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'YeonsikPresence\YeonsikPresence.csproj'
$dist = Join-Path $PSScriptRoot 'dist'
# The full controller ZIP and user shortcuts also live here.
New-Item -ItemType Directory -Path $dist -Force | Out-Null
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $dist
if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
$exe = Join-Path $dist 'YeonsikPresence.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Publish completed but YeonsikPresence.exe was not found." }
Write-Host "Publish succeeded: $exe"
