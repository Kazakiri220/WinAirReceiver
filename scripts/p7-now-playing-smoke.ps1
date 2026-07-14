param(
    [string]$ProcessName = "WinAirReceiver.Windows"
)

$ErrorActionPreference = "Stop"

Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class WinAirReceiverGuiResources
{
    [DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr hProcess, int uiFlags);

    public static int GetGdiObjects(IntPtr handle)
    {
        return GetGuiResources(handle, 0);
    }
}
"@

function Get-WinAirReceiverProcess {
    Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
        Sort-Object StartTime -Descending |
        Select-Object -First 1
}

$process = Get-WinAirReceiverProcess
if (-not $process) {
    Write-Host "WinAirReceiver process not found. Start the tray app first, then rerun this script."
    exit 2
}

$baselineGdi = [WinAirReceiverGuiResources]::GetGdiObjects($process.Handle)

Write-Host "P7 Now Playing / GDI smoke checklist"
Write-Host "Process: $($process.ProcessName) pid=$($process.Id)"
Write-Host "Baseline GDI objects: $baselineGdi"
Write-Host ""
Write-Host "Manual checks:"
Write-Host "1. Double-click the tray icon; the Now Playing window opens. Double-click again or close the window; the app keeps running in the tray."
Write-Host "2. Start real iPhone playback. Confirm artwork, title, artist, album, progress, and volume update without UI freezes."
Write-Host "3. Use the Now Playing Previous / Play-Pause / Next buttons. Confirm they control the iPhone through DACP."
Write-Host "4. Rapidly change tracks at least 50 times from the sender."
Write-Host "5. Rerun this script and compare GDI objects. The count may move, but it must not grow monotonically across repeated track-change passes."
Write-Host ""
Write-Host "Result evidence to record:"
Write-Host "- final GDI object count after rapid track changes"
Write-Host "- whether any artwork decode, cross-thread, or disposed-image exception appeared in the log"
