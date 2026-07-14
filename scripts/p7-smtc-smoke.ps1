param(
    [string]$ProcessName = "WinAirReceiver.Windows"
)

$ErrorActionPreference = "Stop"

$osVersion = [Environment]::OSVersion.Version
$process = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
    Sort-Object StartTime -Descending |
    Select-Object -First 1

Write-Host "P7 Toast / SMTC manual smoke checklist"
Write-Host "Windows version: $osVersion"
if ($osVersion.Build -lt 19041) {
    Write-Host "FAIL: Windows build 19041 or newer is required for this P7 path."
    exit 2
}

if ($process) {
    Write-Host "WinAirReceiver process: pid=$($process.Id) started=$($process.StartTime)"
}
else {
    Write-Host "WinAirReceiver process not found. Start the tray app before the manual checks."
}

Write-Host ""
Write-Host "Manual checks:"
Write-Host "1. Start WinAirReceiver in normal mode, not portable mode. Confirm notification registration is attempted without a popup on failure."
Write-Host "2. Start real iPhone playback. Confirm the Windows media overlay shows title and artist."
Write-Host "3. Press hardware Play/Pause. Confirm it maps to DACP and changes playback on the iPhone."
Write-Host "4. Press hardware Next and Previous. Confirm both map to DACP."
Write-Host "5. Stop or disconnect playback. Confirm SMTC clears or marks stopped."
Write-Host "6. Trigger a receiver fault. Confirm one fault toast appears, then repeat within 30 seconds and confirm it is debounced."
Write-Host "7. Disconnect a sender after more than 10 seconds of playback. Confirm one unexpected-disconnect toast appears."
Write-Host ""
Write-Host "Expected arbitration behavior:"
Write-Host "- Media keys route to WinAirReceiver only when Windows treats it as the most-recently-active media session."
Write-Host "- Artwork in the media overlay is optional for the MVP pass."
