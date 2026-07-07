param(
    [string]$ArtifactsDir = "",
    [string]$PublishDir = "",
    [string]$ConfigDir = "",
    [switch]$NoRestore,
    [switch]$SkipPublish,
    [switch]$PrepareOnly,
    [int]$MinSuccessfulSessions = 1,
    [int]$MinDistinctTracks = 1,
    [switch]$AllowMetadataProblems,
    [switch]$AllowPlaybackProblems
)

$ErrorActionPreference = "Stop"

function Invoke-Step {
    param(
        [string]$Name,
        [scriptblock]$Action
    )

    Write-Host ""
    Write-Host "==> $Name"
    & $Action
}

function Assert-UnderDirectory {
    param(
        [string]$Parent,
        [string]$Child
    )

    $parentFull = [System.IO.Path]::GetFullPath($Parent).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $childFull = [System.IO.Path]::GetFullPath($Child).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if (-not $childFull.StartsWith($parentFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to use path outside expected directory. Parent=$parentFull Child=$childFull"
    }
}

function Get-DetailValue {
    param(
        [object]$Details,
        [string]$Name
    )

    if (-not $Details) {
        return $null
    }

    $property = $Details.PSObject.Properties[$Name]
    if ($property) {
        return $property.Value
    }

    return $null
}

function Get-SessionKey {
    param([object]$Event)

    if ($Event.sessionId) {
        return [string]$Event.sessionId
    }

    return "<none>"
}

function Get-TrackKey {
    param([object]$Event)

    $title = [string](Get-DetailValue $Event.details "title")
    $artist = [string](Get-DetailValue $Event.details "artist")
    $album = [string](Get-DetailValue $Event.details "album")
    if ([string]::IsNullOrWhiteSpace($title)) {
        return $null
    }

    return "$title`t$artist`t$album"
}

function Read-JsonLineEvents {
    param([string]$LogFile)

    $events = @()
    $lineNumber = 0
    foreach ($line in Get-Content -LiteralPath $LogFile) {
        $lineNumber++
        if ([string]::IsNullOrWhiteSpace($line)) {
            continue
        }

        try {
            $event = $line | ConvertFrom-Json
            $event | Add-Member -NotePropertyName "_lineNumber" -NotePropertyValue $lineNumber
            $events += $event
        }
        catch {
            Write-Warning "Skipping invalid JSONL line $lineNumber."
        }
    }

    return $events
}

function Resolve-LatestLogFile {
    param([string]$Directory)

    if (-not (Test-Path -LiteralPath $Directory)) {
        throw "No config/log directory found: $Directory"
    }

    $latest = Get-ChildItem -LiteralPath $Directory -Filter "winaireceiver-*.jsonl" -File |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1

    if (-not $latest) {
        throw "No WinAirReceiver JSONL log found in: $Directory"
    }

    return $latest.FullName
}

function New-IphoneRegressionSummary {
    param(
        [string]$LogFile,
        [int]$MinSuccessfulSessions,
        [int]$MinDistinctTracks,
        [bool]$AllowMetadataProblems,
        [bool]$AllowPlaybackProblems
    )

    $events = Read-JsonLineEvents -LogFile $LogFile
    $rtspRequests = @($events | Where-Object { $_.event -eq "rtsp_request" })
    $clientConnected = @($events | Where-Object { $_.event -eq "client_connected" })
    $clientDisconnected = @($events | Where-Object { $_.event -eq "client_disconnected" })
    $appleChallengeResponses = @($events | Where-Object { $_.event -eq "apple_challenge_response_created" })
    $raopKeyLoaded = @($events | Where-Object { $_.event -eq "raop_key_loaded" })
    $raopKeyNotConfigured = @($events | Where-Object { $_.event -eq "raop_key_not_configured" })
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
    $receiverFailures = @($events | Where-Object { $_.event -eq "windows_receiver_failed" })
    $metadataEvents = @($events | Where-Object { $_.event -eq "now_playing_metadata" })
    $emptyMetadataEvents = @($events | Where-Object { $_.event -eq "now_playing_metadata_empty" })
    $metadataParseFailures = @($events | Where-Object { $_.event -eq "now_playing_metadata_parse_failed" })
    $artworkImages = @($events | Where-Object {
            $_.event -eq "now_playing_artwork" `
                -and ([string](Get-DetailValue $_.details "mimeType")).StartsWith("image/") `
                -and (Get-DetailValue $_.details "bytes") -gt 0
        })
    $progressEvents = @($events | Where-Object { $_.event -eq "now_playing_progress" })
    $volumeEvents = @($events | Where-Object { $_.event -eq "now_playing_volume" })

    $methodCounts = @{}
    foreach ($request in $rtspRequests) {
        $method = [string](Get-DetailValue $request.details "method")
        if (-not $method) {
            continue
        }

        if (-not $methodCounts.ContainsKey($method)) {
            $methodCounts[$method] = 0
        }

        $methodCounts[$method]++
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
        $sessionSucceeded = $recordedSessions.ContainsKey($sessionId) -and $decryptReadySessions.ContainsKey($sessionId) -and $decodedCount -ge 1
        if ($sessionSucceeded) {
            $successfulSessions += $sessionId
        }
    }

    $tracks = [ordered]@{}
    foreach ($event in $metadataEvents) {
        $key = Get-TrackKey $event
        if (-not $key) {
            continue
        }

        if (-not $tracks.Contains($key)) {
            $tracks[$key] = $event
        }
    }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("Log file: $LogFile")
    $lines.Add("Events: $($events.Count)")
    $lines.Add("RTSP client connections: $($clientConnected.Count)")
    $lines.Add("RTSP client disconnects: $($clientDisconnected.Count)")
    $lines.Add("Apple-Challenge responses: $($appleChallengeResponses.Count)")
    $lines.Add("RAOP key loaded events: $($raopKeyLoaded.Count)")
    $lines.Add("RAOP key not configured warnings: $($raopKeyNotConfigured.Count)")
    $lines.Add("RAOP decrypt-ready sessions: $($decryptReadySessions.Count)")
    $lines.Add("Successful playback sessions: $($successfulSessions.Count)")
    $lines.Add("Sampled RTP data packets: $($dataPackets.Count)")
    $lines.Add("PCM decoded packets: $($pcmDecoded.Count)")
    $lines.Add("Sampled playback accepted packets: $($playbackAccepted.Count)")
    $lines.Add("PCM decode errors: $($pcmErrors.Count)")
    $lines.Add("ALAC header errors: $($alacErrors.Count)")
    $lines.Add("Playback write problems: $($playbackProblems.Count)")
    $lines.Add("Playback reset failures: $($playbackResetFailures.Count)")
    $lines.Add("RTSP read failures: $($rtspReadFailures.Count)")
    $lines.Add("RTP receiver failures: $($rtpFailures.Count)")
    $lines.Add("Receiver failures: $($receiverFailures.Count)")
    $lines.Add("Now Playing metadata events: $($metadataEvents.Count)")
    $lines.Add("Distinct tracks with title: $($tracks.Count)")
    $lines.Add("Artwork image events: $($artworkImages.Count)")
    $lines.Add("Progress events: $($progressEvents.Count)")
    $lines.Add("Volume events: $($volumeEvents.Count)")
    $lines.Add("Empty metadata events: $($emptyMetadataEvents.Count)")
    $lines.Add("Metadata parse failures: $($metadataParseFailures.Count)")

    if ($methodCounts.Count -gt 0) {
        $lines.Add("")
        $lines.Add("RTSP method counts:")
        foreach ($key in ($methodCounts.Keys | Sort-Object)) {
            $lines.Add("  ${key}: $($methodCounts[$key])")
        }
    }

    if ($tracks.Count -gt 0) {
        $lines.Add("")
        $lines.Add("Distinct tracks:")
        foreach ($entry in $tracks.GetEnumerator()) {
            $parts = $entry.Key -split "`t", 3
            $title = $parts[0]
            $artist = if ($parts.Count -gt 1 -and $parts[1]) { $parts[1] } else { "(unknown artist)" }
            $album = if ($parts.Count -gt 2 -and $parts[2]) { $parts[2] } else { "(unknown album)" }
            $lines.Add("  - $title / $artist / $album")
        }
    }

    $lines.Add("")
    $lines.Add("P5-W3 published-exe iPhone playback interpretation:")

    $passed = $true
    if ($raopKeyLoaded.Count -eq 0) {
        $lines.Add("- FAIL: no RAOP key loaded event was logged.")
        $passed = $false
    }

    if ($raopKeyNotConfigured.Count -gt 0) {
        $lines.Add("- FAIL: receiver logged RAOP key not configured.")
        $passed = $false
    }

    if ($appleChallengeResponses.Count -eq 0) {
        $lines.Add("- FAIL: no Apple-Challenge response was created.")
        $passed = $false
    }

    if (-not $methodCounts.ContainsKey("SETUP") -or -not $methodCounts.ContainsKey("RECORD")) {
        $lines.Add("- FAIL: RTSP SETUP and RECORD were not both observed.")
        $passed = $false
    }

    if ($successfulSessions.Count -lt $MinSuccessfulSessions) {
        $lines.Add("- FAIL: successful playback sessions $($successfulSessions.Count) is below required minimum $MinSuccessfulSessions.")
        $passed = $false
    }

    if ($decryptReady.Count -eq 0) {
        $lines.Add("- FAIL: no RAOP stream reported decryptReady=true.")
        $passed = $false
    }

    if ($pcmDecoded.Count -eq 0) {
        $lines.Add("- FAIL: no sampled RTP data packet reported pcmDecoded=true.")
        $passed = $false
    }

    if ($playbackAccepted.Count -eq 0) {
        $lines.Add("- FAIL: no sampled decoded PCM packet reported pcmPlaybackAccepted=true.")
        $passed = $false
    }

    if ($tracks.Count -lt $MinDistinctTracks) {
        $lines.Add("- FAIL: distinct track count $($tracks.Count) is below required minimum $MinDistinctTracks.")
        $passed = $false
    }

    if ($progressEvents.Count -eq 0) {
        $lines.Add("- FAIL: no Now Playing progress event was logged.")
        $passed = $false
    }

    if ($volumeEvents.Count -eq 0) {
        $lines.Add("- FAIL: no Now Playing volume event was logged.")
        $passed = $false
    }

    if ($pcmErrors.Count -gt 0) {
        $lines.Add("- FAIL: at least one sampled data packet reported pcmDecodeError.")
        $passed = $false
    }

    if ($alacErrors.Count -gt 0) {
        $lines.Add("- FAIL: at least one sampled data packet reported alacFrameHeaderError.")
        $passed = $false
    }

    if ($playbackProblems.Count -gt 0 -and -not $AllowPlaybackProblems) {
        $lines.Add("- FAIL: playback write pressure/error events were logged.")
        $passed = $false
    }

    if ($playbackResetFailures.Count -gt 0) {
        $lines.Add("- FAIL: playback reset failures were logged.")
        $passed = $false
    }

    if ($rtspReadFailures.Count -gt 0) {
        $lines.Add("- FAIL: RTSP read failures were logged.")
        $passed = $false
    }

    if ($rtpFailures.Count -gt 0) {
        $lines.Add("- FAIL: RTP receiver failures/socket errors were logged.")
        $passed = $false
    }

    if ($receiverFailures.Count -gt 0) {
        $lines.Add("- FAIL: receiver failure events were logged.")
        $passed = $false
    }

    if (($emptyMetadataEvents.Count -gt 0 -or $metadataParseFailures.Count -gt 0) -and -not $AllowMetadataProblems) {
        $lines.Add("- FAIL: unsupported or malformed metadata events were logged.")
        $passed = $false
    }

    if ($passed) {
        $lines.Add("- PASS: published exe iPhone playback regression criteria were satisfied.")
    }

    return [pscustomobject]@{
        Passed = $passed
        Lines = $lines.ToArray()
    }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$artifactsRoot = Join-Path $repo "artifacts"
if (-not $ArtifactsDir) {
    $ArtifactsDir = Join-Path $artifactsRoot "p5w3-iphone-playback-regression"
}

Assert-UnderDirectory -Parent $artifactsRoot -Child $ArtifactsDir

if (-not $PublishDir) {
    $PublishDir = Join-Path $ArtifactsDir "release\win-x64"
}

if (-not $ConfigDir) {
    $ConfigDir = Join-Path $ArtifactsDir "config"
}

Assert-UnderDirectory -Parent $ArtifactsDir -Child $ConfigDir

$summaryPath = Join-Path $ArtifactsDir "iphone-playback-regression-summary.txt"
$manifestPath = Join-Path $ArtifactsDir "iphone-playback-regression.txt"
$exe = Join-Path $PublishDir "WinAirReceiver.Windows.exe"

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

if (-not $SkipPublish) {
    $publishArgs = @{
        PublishDir = $PublishDir
    }

    if ($NoRestore) {
        $publishArgs.NoRestore = $true
    }

    Invoke-Step "Publish Windows single-file release" {
        & (Join-Path $PSScriptRoot "p1w4-publish-windows.ps1") @publishArgs
        if ($LASTEXITCODE -ne 0) {
            throw "Publish script failed with exit code $LASTEXITCODE."
        }
    }
}

if (-not (Test-Path -LiteralPath $exe)) {
    throw "Published exe was not found: $exe"
}

$managedDlls = @(Get-ChildItem -LiteralPath $PublishDir -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
if ($managedDlls.Count -gt 0) {
    throw "Release output is not single-file; found managed DLLs: $($managedDlls.Name -join ', ')"
}

if ($PrepareOnly) {
    New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null
    Write-Host ""
    Write-Host "P5-W3 manual regression is prepared."
    Write-Host "Run this command, connect the iPhone to the receiver, play media, then exit WinAirReceiver from the tray:"
    Write-Host "cmd /c scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PublishDir `"$PublishDir`" -ArtifactsDir `"$ArtifactsDir`""
    Write-Host ""
    Write-Host "Published exe: $exe"
    Write-Host "Config/log dir: $ConfigDir"
    exit 0
}

if (Test-Path -LiteralPath $ConfigDir) {
    Remove-Item -LiteralPath $ConfigDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null

Invoke-Step "Run published exe for manual iPhone playback regression" {
    Write-Host "Published exe: $exe"
    Write-Host "Config/log dir: $ConfigDir"
    Write-Host ""
    Write-Host "Manual actions while the tray app is running:"
    Write-Host "1. Select the WinAirReceiver AirPlay target from the iPhone."
    Write-Host "2. Play real media long enough to hear audio."
    Write-Host "3. Change track at least once if possible."
    Write-Host "4. Adjust volume at least once if possible."
    Write-Host "5. Exit WinAirReceiver from the tray menu when done."
    Write-Host ""

    $argumentList = @(
        "--config-dir",
        "`"$ConfigDir`""
    )
    $process = Start-Process -FilePath $exe -ArgumentList $argumentList -WorkingDirectory $PublishDir -Wait -PassThru
    try {
        if ($process.ExitCode -ne 0) {
            throw "Published exe exited with code $($process.ExitCode)."
        }
    }
    finally {
        $process.Dispose()
    }
}

Invoke-Step "Summarize iPhone playback regression log" {
    $logFile = Resolve-LatestLogFile -Directory $ConfigDir
    $summary = New-IphoneRegressionSummary `
        -LogFile $logFile `
        -MinSuccessfulSessions $MinSuccessfulSessions `
        -MinDistinctTracks $MinDistinctTracks `
        -AllowMetadataProblems:$AllowMetadataProblems `
        -AllowPlaybackProblems:$AllowPlaybackProblems

    $summary.Lines | Set-Content -LiteralPath $summaryPath -Encoding ASCII
    $summary.Lines | ForEach-Object { Write-Host $_ }

    $manifest = @(
        $(if ($summary.Passed) { "PASS" } else { "FAIL" }),
        "capturedAt=$([DateTimeOffset]::Now.ToString('O'))",
        "artifactsDir=$ArtifactsDir",
        "publishDir=$PublishDir",
        "configDir=$ConfigDir",
        "logFile=$logFile",
        "summary=$summaryPath",
        "minSuccessfulSessions=$MinSuccessfulSessions",
        "minDistinctTracks=$MinDistinctTracks",
        "allowMetadataProblems=$AllowMetadataProblems",
        "allowPlaybackProblems=$AllowPlaybackProblems"
    )
    $manifest | Set-Content -LiteralPath $manifestPath -Encoding ASCII

    if (-not $summary.Passed) {
        throw "Published-exe iPhone playback regression did not pass. Summary: $summaryPath"
    }
}

Write-Host ""
Write-Host "Published-exe iPhone playback regression PASS"
Write-Host "Manifest: $manifestPath"
