param(
    [string]$Name = "Windows AirPlay",
    [int]$RtspPort = 5000,
    [string]$Interface = "192.168.50.194",
    [string]$ConfigDir = ".\logs",
    [string]$RaopKeyFile = "",
    [int]$RunSeconds = 0
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $repo "artifacts\week1-poc\win-x64\WinAirReceiver.Poc.exe"

if (-not (Test-Path -LiteralPath $exe)) {
    throw "PoC executable not found at $exe. Run dotnet publish first or use scripts\run-poc.ps1."
}

if (-not $RaopKeyFile) {
    $defaultKey = Join-Path $repo ".secrets\raop-key.b64"
    if (Test-Path -LiteralPath $defaultKey) {
        $RaopKeyFile = $defaultKey
    }
}

$argsList = @(
    "--name", $Name,
    "--rtsp-port", $RtspPort.ToString(),
    "--interface", $Interface
)

if ($ConfigDir) {
    $argsList += @("--config-dir", $ConfigDir)
}

if ($RaopKeyFile) {
    $argsList += @("--raop-key-file", $RaopKeyFile)
}

if ($RunSeconds -gt 0) {
    $argsList += @("--run-seconds", $RunSeconds.ToString())
}

& $exe @argsList