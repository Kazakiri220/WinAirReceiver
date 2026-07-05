param(
    [string]$Name = "Windows AirPlay",
    [int]$RtspPort = 5000,
    [string]$Interface = "192.168.50.194",
    [string]$ConfigDir = ".\logs\week5-lifecycle",
    [string]$RaopKeyFile = "",
    [int]$RunSeconds = 600,
    [switch]$SkipBuild,
    [switch]$StopExisting,
    [switch]$UseArtifactsOutput,
    [switch]$SkipSummary,
    [switch]$AllowPlaybackProblems
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$week3Test = Join-Path $repo "scripts\week3-test.ps1"
$summarizer = Join-Path $repo "scripts\week5-summarize-lifecycle-logs.ps1"
$powerShell = (Get-Process -Id $PID).Path

Write-Host "Week5 manual lifecycle test"
Write-Host ""
Write-Host "Manual actions while the receiver is running:"
Write-Host "  1. Connect the iPhone to '$Name' and play audio for at least 15 seconds."
Write-Host "  2. Pause and resume playback 3 times. After each resume, let audio play for at least 10 seconds."
Write-Host "  3. Disconnect the AirPlay route and reconnect it 3 times. After each reconnect, play for at least 10 seconds."
Write-Host "  4. Do not skip tracks during this run; track changes can look like pause/resume in RTSP logs."
Write-Host ""

$argsList = @(
    "-Name", $Name,
    "-RtspPort", $RtspPort.ToString(),
    "-Interface", $Interface,
    "-ConfigDir", $ConfigDir,
    "-RunSeconds", $RunSeconds.ToString(),
    "-SkipSummary"
)

if ($RaopKeyFile) { $argsList += @("-RaopKeyFile", $RaopKeyFile) }
if ($SkipBuild) { $argsList += "-SkipBuild" }
if ($StopExisting) { $argsList += "-StopExisting" }
if ($UseArtifactsOutput) { $argsList += "-UseArtifactsOutput" }

& $powerShell -NoProfile -ExecutionPolicy Bypass -File $week3Test @argsList
$pocExitCode = $LASTEXITCODE
if ($pocExitCode -ne 0) {
    Write-Host "PoC exited with code $pocExitCode."
    exit $pocExitCode
}

if ($SkipSummary) {
    exit 0
}

Write-Host ""
$summaryArgs = @("-LogDir", $ConfigDir)
if ($AllowPlaybackProblems) { $summaryArgs += "-AllowPlaybackProblems" }
& $powerShell -NoProfile -ExecutionPolicy Bypass -File $summarizer @summaryArgs
exit $LASTEXITCODE
