param(
    [string]$LogDir = ".\test_log(temp)",
    [string]$LogFile = "",
    [int]$MinDistinctTracks = 3,
    [switch]$AllowMetadataProblems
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

$metadataEvents = @($events | Where-Object { $_.event -eq "now_playing_metadata" })
$emptyMetadataEvents = @($events | Where-Object { $_.event -eq "now_playing_metadata_empty" })
$metadataParseFailures = @($events | Where-Object { $_.event -eq "now_playing_metadata_parse_failed" })
$artworkEvents = @($events | Where-Object { $_.event -eq "now_playing_artwork" })
$artworkImages = @($artworkEvents | Where-Object { ([string](Get-DetailValue $_.details "mimeType")).StartsWith("image/") -and (Get-DetailValue $_.details "bytes") -gt 0 })
$progressEvents = @($events | Where-Object { $_.event -eq "now_playing_progress" })
$volumeEvents = @($events | Where-Object { $_.event -eq "now_playing_volume" })

$tracks = [ordered]@{}
foreach ($event in $metadataEvents) {
    $key = Get-TrackKey $event
    if (-not $key) { continue }
    if (-not $tracks.Contains($key)) {
        $tracks[$key] = $event
    }
}

Write-Host "Log file: $resolvedLogFile"
Write-Host "Events: $($events.Count)"
Write-Host "Now Playing metadata events: $($metadataEvents.Count)"
Write-Host "Distinct tracks with title: $($tracks.Count)"
Write-Host "Artwork image events: $($artworkImages.Count)"
Write-Host "Progress events: $($progressEvents.Count)"
Write-Host "Volume events: $($volumeEvents.Count)"
Write-Host "Empty metadata events: $($emptyMetadataEvents.Count)"
Write-Host "Metadata parse failures: $($metadataParseFailures.Count)"

if ($tracks.Count -gt 0) {
    Write-Host ""
    Write-Host "Distinct tracks:"
    foreach ($entry in $tracks.GetEnumerator()) {
        $parts = $entry.Key -split "`t", 3
        $title = $parts[0]
        $artist = if ($parts.Count -gt 1 -and $parts[1]) { $parts[1] } else { "(unknown artist)" }
        $album = if ($parts.Count -gt 2 -and $parts[2]) { $parts[2] } else { "(unknown album)" }
        Write-Host "  - $title / $artist / $album"
    }
}

Write-Host ""
Write-Host "P2-W2 Now Playing interpretation:"

$passed = $true
if ($tracks.Count -lt $MinDistinctTracks) {
    Write-Host "- FAIL: distinct track count $($tracks.Count) is below required minimum $MinDistinctTracks."
    $passed = $false
}

if ($artworkImages.Count -eq 0) {
    Write-Host "- FAIL: no non-empty artwork image event was logged."
    $passed = $false
}

if ($progressEvents.Count -eq 0) {
    Write-Host "- FAIL: no progress event was logged."
    $passed = $false
}

if ($volumeEvents.Count -eq 0) {
    Write-Host "- FAIL: no volume event was logged."
    $passed = $false
}

if (($emptyMetadataEvents.Count -gt 0 -or $metadataParseFailures.Count -gt 0) -and -not $AllowMetadataProblems) {
    Write-Host "- FAIL: unsupported or malformed metadata events were logged."
    Write-Host "  Re-run with -AllowMetadataProblems only when manually classifying a known sender issue."
    $passed = $false
}

if ($passed) {
    Write-Host "- PASS: Now Playing logs satisfy P2-W2 track-change and metadata evidence criteria."
    exit 0
}

exit 1
