# Optional Claude Code statusLine command. Never persist the raw status payload.
$ErrorActionPreference = 'Stop'
try {
    [Console]::InputEncoding = [Text.Encoding]::UTF8
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $windows = @{}
    $display = @()
    foreach ($name in 'five_hour', 'seven_day') {
        $source = $payload.rate_limits.$name
        if ($null -eq $source) { continue }
        $window = @{}
        $percent = $source.used_percentage
        if (($percent -is [int] -or $percent -is [long] -or $percent -is [double]) -and
            $percent -ge 0 -and $percent -le 100) {
            $window.used_percentage = $percent
            $display += "$name $percent% used"
        }
        $reset = $source.resets_at
        if (($reset -is [int] -or $reset -is [long]) -and $reset -gt 0 -and $reset -le 253402300799) {
            $window.resets_at = $reset
        }
        if ($window.Count) { $windows[$name] = $window }
    }
    $json = @{
        captured_at = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        rate_limits = $windows
    } | ConvertTo-Json -Depth 4 -Compress
    $folder = Join-Path $env:LOCALAPPDATA 'YeonsikPresence'
    [void][IO.Directory]::CreateDirectory($folder)
    $path = Join-Path $folder 'claude-usage.json'
    $temporary = Join-Path $folder ([IO.Path]::GetRandomFileName())
    try {
        [IO.File]::WriteAllText($temporary, $json, [Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($path)) {
            [IO.File]::Replace($temporary, $path, [NullString]::Value)
        } else {
            [IO.File]::Move($temporary, $path)
        }
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
    if ($display.Count) { $display -join ' | ' } else { 'Claude usage UNKNOWN' }
} catch {
    'Claude usage UNKNOWN'
    exit 1
}
