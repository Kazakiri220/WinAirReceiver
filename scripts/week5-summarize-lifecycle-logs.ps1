param(
    [string]$LogDir = ".\logs\week5-lifecycle",
    [string]$LogFile = "",
    [int]$MinPauseResumeCycles = 3,
    [int]$MinReconnectCycles = 3,
    [int]$MinDecodedPacketsPerSuccessfulSession = 1,
    [switch]$AllowPlaybackProblems
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot

function Resolve-LogFile {
    param(
        [string]$Directory,
        [string]$File
    )

    if ($File) {
        if ([System.IO.Path]::IsPathRooted($File)) {
            return $File
        }

        return Join-Path $repo $File
    }

    $resolvedLogDir = if ([System.IO.Path]::IsPathRooted($Directory)) { $Directory } else { Join-Path $repo $Directory }
    if (-not (Test-Path -LiteralPath $resolvedLogDir)) {
        Write-Host "No log directory found: $resolvedLogDir"
        exit 2
    }

    $latest = Get-ChildItem -LiteralPath $resolvedLogDir -Filter "*.jsonl" |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1

    if (-not $latest) {
        Write-Host "No .jsonl files found in: $resolvedLogDir"
        exit 2
    }

    return $latest.FullName
}

function Get-DetailValue {
    param(
        [object]$Details,
        [string]$Name
    )

    if (-not $Details) { return $null }
    $property = $Details.PSObject.Properties[$Name]
    if ($property) { return $property.Value }
    return $null
}

function Get-SessionKey {
    param([object]$Event)

    if ($Event.sessionId) {
        return [string]$Event.sessionId
    }

    return "<none>"
}

$resolvedLogFile = Resolve-LogFile -Directory $LogDir -File $LogFile
if (-not (Test-Path -LiteralPath $resolvedLogFile)) {
    throw "Log file not found: $resolvedLogFile"
}

$events = @()
$lineNumber = 0
foreach ($line in Get-Content -LiteralPath $resolvedLogFile) {
    $lineNumber++
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    try {
        $event = $line | ConvertFrom-Json
        $event | Add-Member -NotePropertyName "_lineNumber" -NotePropertyValue $lineNumber
        $events += $event
    } catch {
        Write-Warning "Skipping invalid JSONL line $lineNumber."
    }
}

$rtspRequests = @($events | Where-Object { $_.event -eq "rtsp_request" })
$clientConnected = @($events | Where-Object { $_.event -eq "client_connected" })
$clientDisconnected = @($events | Where-Object { $_.event -eq "client_disconnected" })
$activeSessionReplaced = @($events | Where-Object { $_.event -eq "active_session_replaced" })
$configured = @($events | Where-Object { $_.event -eq "raop_audio_stream_configured" })
$decryptReady = @($configured | Where-Object { (Get-DetailValue $_.details "decryptReady") -eq $true })
$dataPackets = @($events | Where-Object { $_.event -eq "rtp_udp_packet" -and (Get-DetailValue $_.details "channel") -eq "data" })
$pcmDecoded = @($dataPackets | Where-Object { (Get-DetailValue $_.details "pcmDecoded") -eq $true })
$playbackAccepted = @($pcmDecoded | Where-Object { (Get-DetailValue $_.details "pcmPlaybackAccepted") -eq $true })
$pcmErrors = @($dataPackets | Where-Object { Get-DetailValue $_.details "pcmDecodeError" })
$alacErrors = @($dataPackets | Where-Object { Get-DetailValue $_.details "alacFrameHeaderError" })
$playbackProblems = @($events | Where-Object { $_.event -eq "audio_playback_write_problem" })
$playbackResetFailures = @($events | Where-Object { $_.event -eq "audio_playback_reset_failed" -or $_.event -eq "wasapi_shared_playback_reset_failed" })
$rtpFailures = @($events | Where-Object { $_.event -eq "rtp_udp_receiver_failed" -or $_.event -eq "rtp_udp_receiver_socket_error" })
$rtspReadFailures = @($events | Where-Object { $_.event -eq "rtsp_read_failed" })

$methodCounts = @{}
foreach ($request in $rtspRequests) {
    $method = [string](Get-DetailValue $request.details "method")
    if (-not $method) { continue }
    if (-not $methodCounts.ContainsKey($method)) {
        $methodCounts[$method] = 0
    }

    $methodCounts[$method]++
}

$resetReasonCounts = @{}
foreach ($reset in @($events | Where-Object { $_.event -eq "audio_playback_reset" })) {
    $reason = [string](Get-DetailValue $reset.details "reason")
    if (-not $reason) { continue }
    if (-not $resetReasonCounts.ContainsKey($reason)) {
        $resetReasonCounts[$reason] = 0
    }

    $resetReasonCounts[$reason]++
}

$pauseResumeCycles = 0
$awaitingResumeBySession = @{}
foreach ($event in $events) {
    $sessionId = Get-SessionKey $event
    if ($sessionId -eq "<none>") {
        continue
    }

    if ($event.event -eq "rtsp_request") {
        $method = [string](Get-DetailValue $event.details "method")
        if ($method -eq "PAUSE" -or $method -eq "FLUSH") {
            $awaitingResumeBySession[$sessionId] = $true
        }

        continue
    }

    $resumedPlayback = $event.event -eq "rtp_udp_packet" `
        -and (Get-DetailValue $event.details "pcmDecoded") -eq $true `
        -and (Get-DetailValue $event.details "pcmPlaybackAccepted") -eq $true
    if (($awaitingResumeBySession.ContainsKey($sessionId)) -and $awaitingResumeBySession[$sessionId] -and $resumedPlayback) {
        $pauseResumeCycles++
        $awaitingResumeBySession[$sessionId] = $false
    }
}

$connectedSessions = @{}
$recordedSessions = @{}
$decryptReadySessions = @{}
$decodedPacketsBySession = @{}
foreach ($event in $events) {
    $sessionId = Get-SessionKey $event
    if ($sessionId -eq "<none>") {
        continue
    }

    if ($event.event -eq "client_connected") {
        $connectedSessions[$sessionId] = $true
    }

    if ($event.event -eq "rtsp_request" -and (Get-DetailValue $event.details "method") -eq "RECORD") {
        $recordedSessions[$sessionId] = $true
    }

    if ($event.event -eq "raop_audio_stream_configured" -and (Get-DetailValue $event.details "decryptReady") -eq $true) {
        $decryptReadySessions[$sessionId] = $true
    }

    if ($event.event -eq "rtp_udp_packet" -and (Get-DetailValue $event.details "pcmDecoded") -eq $true) {
        if (-not $decodedPacketsBySession.ContainsKey($sessionId)) {
            $decodedPacketsBySession[$sessionId] = 0
        }

        $decodedPacketsBySession[$sessionId]++
    }
}

$successfulSessions = @()
foreach ($sessionId in $connectedSessions.Keys) {
    $decodedCount = if ($decodedPacketsBySession.ContainsKey($sessionId)) { $decodedPacketsBySession[$sessionId] } else { 0 }
    $sessionSucceeded = $recordedSessions.ContainsKey($sessionId) -and $decryptReadySessions.ContainsKey($sessionId) -and $decodedCount -ge $MinDecodedPacketsPerSuccessfulSession
    if ($sessionSucceeded) {
        $successfulSessions += $sessionId
    }
}

$reconnectCycles = [Math]::Max(0, $successfulSessions.Count - 1)

Write-Host "Log file: $resolvedLogFile"
Write-Host "Events: $($events.Count)"
Write-Host "RTSP client connections: $($clientConnected.Count)"
Write-Host "RTSP client disconnects: $($clientDisconnected.Count)"
Write-Host "Active session replacements: $($activeSessionReplaced.Count)"
Write-Host "RAOP decrypt-ready sessions: $($decryptReadySessions.Count)"
Write-Host "Sampled RTP data packets: $($dataPackets.Count)"
Write-Host "PCM decoded packets: $($pcmDecoded.Count)"
Write-Host "Sampled playback accepted packets: $($playbackAccepted.Count)"
Write-Host "PCM decode errors: $($pcmErrors.Count)"
Write-Host "ALAC header errors: $($alacErrors.Count)"
Write-Host "Playback write problems: $($playbackProblems.Count)"
Write-Host "Playback reset failures: $($playbackResetFailures.Count)"
Write-Host "RTSP read failures: $($rtspReadFailures.Count)"
Write-Host "RTP receiver failures: $($rtpFailures.Count)"
Write-Host "Successful playback sessions: $($successfulSessions.Count)"
Write-Host "Reconnect cycles inferred from successful sessions: $reconnectCycles"
Write-Host "Pause/resume cycles inferred from PAUSE-or-FLUSH followed by accepted PCM playback in the same session: $pauseResumeCycles"

if ($methodCounts.Count -gt 0) {
    Write-Host ""
    Write-Host "RTSP method counts:"
    foreach ($key in ($methodCounts.Keys | Sort-Object)) {
        Write-Host "  ${key}: $($methodCounts[$key])"
    }
}

if ($resetReasonCounts.Count -gt 0) {
    Write-Host ""
    Write-Host "Playback reset reasons:"
    foreach ($key in ($resetReasonCounts.Keys | Sort-Object)) {
        Write-Host "  ${key}: $($resetReasonCounts[$key])"
    }
}

Write-Host ""
Write-Host "Week5 lifecycle interpretation:"

$passed = $true
if ($pauseResumeCycles -lt $MinPauseResumeCycles) {
    Write-Host "- FAIL: pause/resume cycles $pauseResumeCycles is below required minimum $MinPauseResumeCycles."
    Write-Host "  Keep each resumed playback running long enough for sampled RTP/PCM logs."
    $passed = $false
}

if ($reconnectCycles -lt $MinReconnectCycles) {
    Write-Host "- FAIL: reconnect cycles $reconnectCycles is below required minimum $MinReconnectCycles."
    Write-Host "  Expected at least $($MinReconnectCycles + 1) successful playback sessions including the initial connection."
    $passed = $false
}

if ($decryptReady.Count -eq 0) {
    Write-Host "- FAIL: no RAOP stream reported decryptReady=true."
    $passed = $false
}

if ($pcmDecoded.Count -eq 0) {
    Write-Host "- FAIL: no sampled RTP data packet reported pcmDecoded=true."
    $passed = $false
}

if ($playbackAccepted.Count -eq 0) {
    Write-Host "- FAIL: no sampled decoded PCM packet reported pcmPlaybackAccepted=true."
    $passed = $false
}

if ($pcmErrors.Count -gt 0) {
    Write-Host "- FAIL: at least one sampled data packet reported pcmDecodeError."
    $passed = $false
}

if ($alacErrors.Count -gt 0) {
    Write-Host "- FAIL: at least one sampled data packet reported alacFrameHeaderError."
    $passed = $false
}

if ($playbackProblems.Count -gt 0 -and -not $AllowPlaybackProblems) {
    Write-Host "- FAIL: playback write pressure/error events were logged."
    Write-Host "  Re-run with -AllowPlaybackProblems only when manually classifying a known output-device issue."
    $passed = $false
}

if ($playbackResetFailures.Count -gt 0) {
    Write-Host "- FAIL: playback reset failures were logged."
    $passed = $false
}

if ($rtspReadFailures.Count -gt 0) {
    Write-Host "- FAIL: RTSP read failures were logged."
    $passed = $false
}

if ($rtpFailures.Count -gt 0) {
    Write-Host "- FAIL: RTP receiver failures/socket errors were logged."
    $passed = $false
}

if ($passed) {
    Write-Host "- PASS: lifecycle logs satisfy Week5 pause/resume and disconnect/reconnect criteria."
    exit 0
}

exit 1
