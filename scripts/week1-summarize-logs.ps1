param(
    [string]$LogDir = ".\logs",
    [string]$LogFile = ""
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot

$resolvedLogFile = $LogFile
if (-not $resolvedLogFile) {
    $resolvedLogDir = if ([System.IO.Path]::IsPathRooted($LogDir)) { $LogDir } else { Join-Path $repo $LogDir }
    if (-not (Test-Path -LiteralPath $resolvedLogDir)) {
        Write-Host "No log directory found: $resolvedLogDir"
        Write-Host "Run .\scripts\week1-test.ps1 first, then test from iPhone."
        exit 2
    }

    $latest = Get-ChildItem -LiteralPath $resolvedLogDir -Filter "*.jsonl" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $latest) {
        Write-Host "No .jsonl files found in: $resolvedLogDir"
        Write-Host "Run .\scripts\week1-test.ps1 first, then test from iPhone."
        exit 2
    }

    $resolvedLogFile = $latest.FullName
} elseif (-not [System.IO.Path]::IsPathRooted($resolvedLogFile)) {
    $resolvedLogFile = Join-Path $repo $resolvedLogFile
}

if (-not (Test-Path -LiteralPath $resolvedLogFile)) {
    throw "Log file not found: $resolvedLogFile"
}

$events = @()
foreach ($line in Get-Content -LiteralPath $resolvedLogFile) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    try {
        $events += $line | ConvertFrom-Json
    } catch {
        Write-Warning "Skipping invalid JSONL line: $line"
    }
}

Write-Host "Log file: $resolvedLogFile"
Write-Host "Events: $($events.Count)"

$startup = $events | Where-Object { $_.event -eq 'poc_startup' } | Select-Object -Last 1
if ($startup) {
    Write-Host "Receiver: $($startup.details.receiverName)"
    Write-Host "Interface: $($startup.details.interfaceAddress)"
    Write-Host "Instance: $($startup.details.instanceName)"
}

$checks = @(
    'mdns_started',
    'mdns_announcement_sent',
    'mdns_response_sent',
    'rtsp_listener_started',
    'client_connected'
)

foreach ($check in $checks) {
    $count = @($events | Where-Object { $_.event -eq $check }).Count
    Write-Host ("{0}: {1}" -f $check, $count)
}

$rtspRequests = @($events | Where-Object { $_.event -eq 'rtsp_request' })
if ($rtspRequests.Count -gt 0) {
    $methods = $rtspRequests | ForEach-Object { $_.details.method } | Where-Object { $_ } | Select-Object -Unique
    Write-Host "RTSP methods: $($methods -join ', ')"
    Write-Host "Last RTSP method: $($rtspRequests[-1].details.method)"
} else {
    Write-Host "RTSP methods: none"
}

$last = $events | Select-Object -Last 1
if ($last) {
    Write-Host "Last event: $($last.stage)/$($last.event)"
}

Write-Host ""
Write-Host "Week1 interpretation:"
if ($rtspRequests.Count -gt 0) {
    Write-Host "- iPhone reached the RTSP server. Send this summary and the last 30-50 log lines back."
} elseif (@($events | Where-Object { $_.event -eq 'mdns_response_sent' }).Count -gt 0) {
    Write-Host "- mDNS queries reached the PoC, but no RTSP request was logged. Check iPhone selection and firewall."
} else {
    Write-Host "- No iPhone mDNS/RTSP activity is visible. Check same Wi-Fi, AP isolation, VPN, and Windows Firewall."
}