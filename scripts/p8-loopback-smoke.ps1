param(
    [string]$ExecutablePath = (Join-Path $PSScriptRoot "..\src\WinAirReceiver.Windows\bin\Debug\net10.0-windows10.0.19041.0\WinAirReceiver.Windows.dll"),
    [ValidateRange(1, 30)]
    [int]$DurationSeconds = 5
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $ExecutablePath -PathType Leaf)) {
    throw "WinAirReceiver executable was not found: $ExecutablePath"
}

$repoDotnet = Join-Path $PSScriptRoot "..\.dotnet"
if (Test-Path -LiteralPath $repoDotnet -PathType Container) {
    $env:DOTNET_ROOT = (Resolve-Path -LiteralPath $repoDotnet).Path
    $env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
}

Write-Host "P8 WASAPI loopback manual smoke"
Write-Host "Play a local audio source for the next $DurationSeconds seconds."
$arguments = @("--loopback-smoke", "--duration-seconds", $DurationSeconds)
if ([IO.Path]::GetExtension($ExecutablePath) -eq ".dll") {
    $dotnet = Join-Path $env:DOTNET_ROOT "dotnet.exe"
    & $dotnet $ExecutablePath @arguments
    exit $LASTEXITCODE
}

$process = Start-Process -FilePath $ExecutablePath -ArgumentList $arguments -NoNewWindow -Wait -PassThru
exit $process.ExitCode
