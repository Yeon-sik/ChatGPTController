#requires -Version 5.1
# The server project references the WinForms app. Publish both executables in one directory.
function Publish-ExperimentApp([string]$AppDir) {
    $project = Join-Path $PSScriptRoot '..\ExperimentController\ExperimentController.csproj'
    if (!(Test-Path -LiteralPath $project -PathType Leaf)) {
        throw 'Extract the entire ZIP including the app directory.'
    }
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None -o $AppDir
    if ($LASTEXITCODE) { throw 'Publish failed. Close both apps and check the .NET SDK.' }
}

function Assert-ExperimentApp([string]$AppDir) {
    $required = @(
        'ExperimentController.exe', 'ExperimentController.dll', 'ExperimentController.deps.json',
        'ExperimentController.runtimeconfig.json', 'wwwroot\index.html', 'wwwroot\app.js',
        'YeonsikPresence.exe', 'YeonsikPresence.dll', 'YeonsikPresence.deps.json',
        'YeonsikPresence.runtimeconfig.json', 'DiscordRPC.dll', 'coreclr.dll', 'e_sqlite3.dll',
        'System.Windows.Forms.dll', 'Microsoft.Web.WebView2.Core.dll',
        'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'
    )
    foreach ($name in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $AppDir $name) -PathType Leaf)) {
            throw "Incomplete GPT Controller installation. Missing file: $name"
        }
    }
}
