param(
    [string]$OutputDir = ".\artifacts\week3-summarizer-smoke"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$resolvedOutputDir = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repo $OutputDir }
$logFile = Join-Path $resolvedOutputDir "synthetic-pass.jsonl"
$summarizer = Join-Path $repo "scripts\week3-summarize-pcm-logs.ps1"

New-Item -ItemType Directory -Force -Path $resolvedOutputDir | Out-Null

$events = @(
    [ordered]@{
        timestamp = "2026-07-05T00:00:00Z"
        level = "information"
        stage = "session"
        sessionId = "synthetic"
        remoteIp = "127.0.0.1"
        event = "client_connected"
        details = [ordered]@{
            remote = "127.0.0.1:50000"
        }
    },
    [ordered]@{
        timestamp = "2026-07-05T00:00:00Z"
        level = "information"
        stage = "rtsp"
        sessionId = "synthetic"
        remoteIp = "127.0.0.1"
        event = "rtsp_request"
        details = [ordered]@{
            method = "ANNOUNCE"
        }
    },
    [ordered]@{
        timestamp = "2026-07-05T00:00:00Z"
        level = "information"
        stage = "rtsp"
        sessionId = "synthetic"
        remoteIp = "127.0.0.1"
        event = "raop_audio_stream_configured"
        details = [ordered]@{
            decryptReady = $true
        }
    }
)

for ($i = 1; $i -le 3; $i++) {
    $events += [ordered]@{
        timestamp = "2026-07-05T00:00:0${i}Z"
        level = "information"
        stage = "rtp"
        sessionId = "synthetic"
        remoteIp = "127.0.0.1"
        event = "rtp_udp_packet"
        details = [ordered]@{
            channel = "data"
            rtpSequenceNumber = $i
            alacFrameHeaderValid = $true
            pcmDecoded = $true
            pcmBytes = 1408
            pcmSampleCount = 352
            pcmChannelCount = 2
            pcmBitsPerSample = 16
            pcmChannelMinimumSamples = @(-100, -101)
            pcmChannelMaximumSamples = @(100, 101)
            pcmChannelPeakAbsoluteSamples = @(100, 101)
            pcmChannelMeanSamples = @(0.1, -0.1)
            pcmChannelZeroSampleCounts = @(2, 3)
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
