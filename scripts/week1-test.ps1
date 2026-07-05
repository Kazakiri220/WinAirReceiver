param(
    [string]$Name = "Windows AirPlay",
    [int]$RtspPort = 5000,
    [string]$Interface = "",
    [string]$ConfigDir = ".\logs",
    [string]$RaopKeyFile = "",
    [int]$RunSeconds = 0
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $repo "artifacts\week1-poc\win-x64\WinAirReceiver.Poc.exe"

if (-not (Test-Path -LiteralPath $exe)) {
    throw "PoC executable not found at $exe. Publish first with: .\.dotnet\dotnet.exe publish .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=embedded -o .\artifacts\week1-poc\win-x64"
}

function Test-PrivateIPv4([string]$ip) {
    $parts = $ip.Split('.') | ForEach-Object { [int]$_ }
    if ($parts.Count -ne 4) { return $false }
    return $parts[0] -eq 10 `
        -or ($parts[0] -eq 172 -and $parts[1] -ge 16 -and $parts[1] -le 31) `
        -or ($parts[0] -eq 192 -and $parts[1] -eq 168) `
        -or ($parts[0] -eq 169 -and $parts[1] -eq 254)
}

if (-not $Interface) {
    $candidate = Get-NetIPConfiguration |
        Where-Object {
            $_.IPv4Address -and
            $_.NetAdapter.Status -eq 'Up' -and
            $_.NetAdapter.InterfaceDescription -notmatch 'Virtual|Hyper-V|VMware|VirtualBox|VPN|TAP|Tunnel'
        } |
        ForEach-Object {
            foreach ($address in $_.IPv4Address) {
                [pscustomobject]@{
                    InterfaceAlias = $_.InterfaceAlias
                    Description = $_.NetAdapter.InterfaceDescription
                    Address = $address.IPAddress
                }
            }
        } |
        Where-Object { Test-PrivateIPv4 $_.Address } |
        Select-Object -First 1

    if (-not $candidate) {
        throw "Could not auto-select a private IPv4 interface. Pass -Interface <ip> explicitly."
    }

    $Interface = $candidate.Address
    Write-Host "Selected interface $($candidate.InterfaceAlias): $Interface"
}

if (-not $RaopKeyFile) {
    $defaultKey = Join-Path $repo ".secrets\raop-key.b64"
    if (Test-Path -LiteralPath $defaultKey) {
        $RaopKeyFile = $defaultKey
    }
}

if ($ConfigDir) {
    $resolvedConfigDir = if ([System.IO.Path]::IsPathRooted($ConfigDir)) { $ConfigDir } else { Join-Path $repo $ConfigDir }
    New-Item -ItemType Directory -Force -Path $resolvedConfigDir | Out-Null
} else {
    $resolvedConfigDir = ""
}

Write-Host "Starting WinAirReceiver Week1 PoC"
Write-Host "Receiver: $Name"
Write-Host "Interface: $Interface"
Write-Host "RTSP port: $RtspPort"
Write-Host "RAOP key: $(if ($RaopKeyFile) { 'configured' } else { 'not configured' })"
if ($resolvedConfigDir) { Write-Host "Logs: $resolvedConfigDir" }
Write-Host "Keep this window open while testing from iPhone. Press Ctrl+C to stop."

$argsList = @(
    "--name", $Name,
    "--rtsp-port", $RtspPort.ToString(),
    "--interface", $Interface
)

if ($resolvedConfigDir) {
    $argsList += @("--config-dir", $resolvedConfigDir)
}

if ($RaopKeyFile) {
    $argsList += @("--raop-key-file", $RaopKeyFile)
}

if ($RunSeconds -gt 0) {
    $argsList += @("--run-seconds", $RunSeconds.ToString())
}

& $exe @argsList