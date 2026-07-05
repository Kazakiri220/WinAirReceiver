param(
    [string]$OutputDir = ".\artifacts\week5-lifecycle-smoke"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$resolvedOutputDir = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repo $OutputDir }
$logFile = Join-Path $resolvedOutputDir "synthetic-pass.jsonl"
$summarizer = Join-Path $repo "scripts\week5-summarize-lifecycle-logs.ps1"

New-Item -ItemType Directory -Force -Path $resolvedOutputDir | Out-Null

$events = @()
for ($session = 1; $session -le 4; $session++) {
    $sessionId = "synthetic$session"
    $events += [ordered]@{
        timestamp = "2026-07-05T00:00:0${session}Z"
        level = "information"
        stage = "session"
        sessionId = $sessionId
        remoteIp = "127.0.0.1"
        event = "client_connected"
        details = [ordered]@{ remote = "127.0.0.1:5000$session" }
    }
    $events += [ordered]@{
        timestamp = "2026-07-05T00:00:0${session}Z"
        level = "information"
        stage = "rtsp"
        sessionId = $sessionId
        remoteIp = "127.0.0.1"
        event = "raop_audio_stream_configured"
        details = [ordered]@{ decryptReady = $true }
    }
    $events += [ordered]@{
        timestamp = "2026-07-05T00:00:0${session}Z"
        level = "information"
        stage = "rtsp"
        sessionId = $sessionId
        remoteIp = "127.0.0.1"
        event = "rtsp_request"
        details = [ordered]@{ method = "RECORD" }
    }
    $events += [ordered]@{
        timestamp = "2026-07-05T00:00:0${session}Z"
        level = "information"
        stage = "rtp"
        sessionId = $sessionId
        remoteIp = "127.0.0.1"
        event = "rtp_udp_packet"
        details = [ordered]@{
            channel = "data"
            pcmDecoded = $true
            pcmPlaybackAccepted = $true
            alacFrameHeaderValid = $true
        }
    }
    $events += [ordered]@{
        timestamp = "2026-07-05T00:00:0${session}Z"
        level = "information"
        stage = "session"
        sessionId = $sessionId
        remoteIp = "127.0.0.1"
        event = "client_disconnected"
        details = [ordered]@{}
    }
}

for ($cycle = 1; $cycle -le 3; $cycle++) {
    $events += [ordered]@{
        timestamp = "2026-07-05T00:01:0${cycle}Z"
        level = "information"
        stage = "rtsp"
        sessionId = "synthetic1"
        remoteIp = "127.0.0.1"
        event = "rtsp_request"
        details = [ordered]@{ method = "FLUSH" }
    }
    $events += [ordered]@{
        timestamp = "2026-07-05T00:01:0${cycle}Z"
        level = "information"
        stage = "rtsp"
        sessionId = "synthetic1"
        remoteIp = "127.0.0.1"
        event = "rtsp_request"
        details = [ordered]@{ method = "RECORD" }
    }
    $events += [ordered]@{
        timestamp = "2026-07-05T00:01:0${cycle}Z"
        level = "information"
        stage = "rtp"
        sessionId = "synthetic1"
        remoteIp = "127.0.0.1"
        event = "rtp_udp_packet"
        details = [ordered]@{
            channel = "data"
            pcmDecoded = $true
            pcmPlaybackAccepted = $true
            alacFrameHeaderValid = $true
        }
    }
}

$events |
    ForEach-Object { $_ | ConvertTo-Json -Depth 8 -Compress } |
    Set-Content -LiteralPath $logFile -Encoding utf8

$powerShell = (Get-Process -Id $PID).Path
Write-Host "Synthetic log: $logFile"
& $powerShell -NoProfile -ExecutionPolicy Bypass -File $summarizer -LogFile $logFile
exit $LASTEXITCODE
