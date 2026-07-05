param(
    [string]$Name = "Windows AirPlay",
    [int]$RtspPort = 5000,
    [string]$Interface = "",
    [string]$ConfigDir = "",
    [string]$RaopKeyFile = "",
    [int]$RunSeconds = 0
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $repo ".dotnet\dotnet.exe"

if (-not (Test-Path -LiteralPath $dotnet)) {
    throw "Local .NET SDK not found at $dotnet. See docs/build.md."
}

if (-not $RaopKeyFile) {
    $defaultKey = Join-Path $repo ".secrets\raop-key.b64"
    if (Test-Path -LiteralPath $defaultKey) {
        $RaopKeyFile = $defaultKey
    }
}

$env:DOTNET_ROOT = Join-Path $repo ".dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"

$argsList = @(
    "run",
    "--project", (Join-Path $repo "src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj"),
    "--",
    "--name", $Name,
    "--rtsp-port", $RtspPort.ToString()
)

if ($Interface) {
    $argsList += @("--interface", $Interface)
}

if ($ConfigDir) {
    $argsList += @("--config-dir", $ConfigDir)
}

if ($RaopKeyFile) {
    $argsList += @("--raop-key-file", $RaopKeyFile)
}

if ($RunSeconds -gt 0) {
    $argsList += @("--run-seconds", $RunSeconds.ToString())
}

& $dotnet @argsList