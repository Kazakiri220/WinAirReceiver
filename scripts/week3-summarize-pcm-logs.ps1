param(
    [string]$LogDir = ".\logs",
    [string]$LogFile = "",
    [int]$ExpectedPcmBytes = 1408,
    [int]$ExpectedSampleCount = 352,
    [int]$ExpectedChannelCount = 2,
    [int]$ExpectedBitsPerSample = 16,
    [int]$MinDecodedPackets = 3,
    [int]$MinNonSilentPackets = 1,
    [int]$MinPeakAbsoluteSample = 1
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

$resolvedLogFile = Resolve-LogFile -Directory $LogDir -File $LogFile
if (-not (Test-Path -LiteralPath $resolvedLogFile)) {
    throw "Log file not found: $resolvedLogFile"
}

$events = @()
foreach ($line in Get-Content -LiteralPath $resolvedLogFile) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    try {
        $events += $line | ConvertFrom-Json
    } catch {
        Write-Warning "Skipping invalid JSONL line."
    }
}

$rtpPackets = @($events | Where-Object { $_.event -eq "rtp_udp_packet" })
$dataPackets = @($rtpPackets | Where-Object { (Get-DetailValue $_.details "channel") -eq "data" })
$mdnsResponses = @($events | Where-Object { $_.event -eq "mdns_response_sent" })
$clientConnected = @($events | Where-Object { $_.event -eq "client_connected" })
$rtspRequests = @($events | Where-Object { $_.event -eq "rtsp_request" })
$configured = @($events | Where-Object { $_.event -eq "raop_audio_stream_configured" })
$decodeReady = @($configured | Where-Object { (Get-DetailValue $_.details "decryptReady") -eq $true })
$alacValid = @($dataPackets | Where-Object { (Get-DetailValue $_.details "alacFrameHeaderValid") -eq $true })
$alacErrors = @($dataPackets | Where-Object { Get-DetailValue $_.details "alacFrameHeaderError" })
$pcmDecoded = @($dataPackets | Where-Object { (Get-DetailValue $_.details "pcmDecoded") -eq $true })
$pcmErrors = @($dataPackets | Where-Object { Get-DetailValue $_.details "pcmDecodeError" })

$shapeMatches = @($pcmDecoded | Where-Object {
    (Get-DetailValue $_.details "pcmBytes") -eq $ExpectedPcmBytes -and
    (Get-DetailValue $_.details "pcmSampleCount") -eq $ExpectedSampleCount -and
    (Get-DetailValue $_.details "pcmChannelCount") -eq $ExpectedChannelCount -and
    (Get-DetailValue $_.details "pcmBitsPerSample") -eq $ExpectedBitsPerSample
})

$nonSilentPackets = @($pcmDecoded | Where-Object {
    $peaks = @(Get-DetailValue $_.details "pcmChannelPeakAbsoluteSamples")
    @($peaks | Where-Object { $_ -ge $MinPeakAbsoluteSample }).Count -gt 0
})

$lastPcm = $pcmDecoded | Select-Object -Last 1

Write-Host "Log file: $resolvedLogFile"
Write-Host "Events: $($events.Count)"
Write-Host "mDNS responses: $($mdnsResponses.Count)"
Write-Host "RTSP client connections: $($clientConnected.Count)"
if ($rtspRequests.Count -gt 0) {
    $methods = $rtspRequests | ForEach-Object { Get-DetailValue $_.details "method" } | Where-Object { $_ } | Select-Object -Unique
    Write-Host "RTSP methods: $($methods -join ', ')"
} else {
    Write-Host "RTSP methods: none"
}
Write-Host "RAOP configured: $($configured.Count)"
Write-Host "RAOP decrypt ready: $($decodeReady.Count)"
Write-Host "Sampled RTP data packets: $($dataPackets.Count)"
Write-Host "ALAC header valid packets: $($alacValid.Count)"
Write-Host "ALAC header error packets: $($alacErrors.Count)"
Write-Host "PCM decoded packets: $($pcmDecoded.Count)"
Write-Host "PCM decode error packets: $($pcmErrors.Count)"
Write-Host "PCM expected shape matches: $($shapeMatches.Count)"
Write-Host "PCM non-silent packets: $($nonSilentPackets.Count)"

if ($lastPcm) {
    Write-Host ""
    Write-Host "Last decoded PCM packet:"
    Write-Host "  sequence: $(Get-DetailValue $lastPcm.details "rtpSequenceNumber")"
    Write-Host "  pcmBytes: $(Get-DetailValue $lastPcm.details "pcmBytes")"
    Write-Host "  pcmSampleCount: $(Get-DetailValue $lastPcm.details "pcmSampleCount")"
    Write-Host "  pcmChannelCount: $(Get-DetailValue $lastPcm.details "pcmChannelCount")"
    Write-Host "  pcmBitsPerSample: $(Get-DetailValue $lastPcm.details "pcmBitsPerSample")"
    Write-Host "  pcmChannelMinimumSamples: $((Get-DetailValue $lastPcm.details "pcmChannelMinimumSamples") -join ', ')"
    Write-Host "  pcmChannelMaximumSamples: $((Get-DetailValue $lastPcm.details "pcmChannelMaximumSamples") -join ', ')"
    Write-Host "  pcmChannelPeakAbsoluteSamples: $((Get-DetailValue $lastPcm.details "pcmChannelPeakAbsoluteSamples") -join ', ')"
    Write-Host "  pcmChannelMeanSamples: $((Get-DetailValue $lastPcm.details "pcmChannelMeanSamples") -join ', ')"
    Write-Host "  pcmChannelZeroSampleCounts: $((Get-DetailValue $lastPcm.details "pcmChannelZeroSampleCounts") -join ', ')"
}

if ($pcmErrors.Count -gt 0) {
    Write-Host ""
    Write-Host "PCM decode errors:"
    $pcmErrors |
        Select-Object -First 5 |
        ForEach-Object { Write-Host "  $(Get-DetailValue $_.details "pcmDecodeError")" }
}

Write-Host ""
Write-Host "Week3 PCM interpretation:"

$passed = $true
if ($decodeReady.Count -eq 0) {
    if ($clientConnected.Count -eq 0) {
        Write-Host "- FAIL: iPhone sent mDNS queries, but no RTSP TCP connection reached the PoC."
        Write-Host "  This run did not reach RAOP setup; reselect the AirPlay audio output route and confirm playback leaves the iPhone speaker."
    } else {
        Write-Host "- FAIL: no RAOP stream reported decryptReady=true."
    }
    $passed = $false
}

if ($pcmDecoded.Count -lt $MinDecodedPackets) {
    Write-Host "- FAIL: decoded PCM packet count $($pcmDecoded.Count) is below required minimum $MinDecodedPackets."
    $passed = $false
}

if ($shapeMatches.Count -lt $MinDecodedPackets) {
    Write-Host "- FAIL: expected PCM shape did not appear often enough."
    Write-Host "  Expected: bytes=$ExpectedPcmBytes, samples=$ExpectedSampleCount, channels=$ExpectedChannelCount, bits=$ExpectedBitsPerSample."
    $passed = $false
}

if ($pcmErrors.Count -gt 0) {
    Write-Host "- FAIL: at least one sampled data packet reported pcmDecodeError."
    $passed = $false
}

if ($nonSilentPackets.Count -lt $MinNonSilentPackets) {
    Write-Host "- FAIL: non-silent PCM packet count $($nonSilentPackets.Count) is below required minimum $MinNonSilentPackets."
    Write-Host "  Required peak absolute sample threshold: $MinPeakAbsoluteSample."
    $passed = $false
}

if ($alacErrors.Count -gt 0) {
    Write-Host "- FAIL: at least one sampled data packet reported alacFrameHeaderError."
    $passed = $false
}

if ($passed) {
    Write-Host "- PASS: live PCM diagnostics match the expected AirPlay 1 ALAC shape in sampled packets."
    exit 0
}

exit 1
