param(
    [string]$Name = "Windows AirPlay",
    [int]$RtspPort = 5000,
    [string]$Interface = "192.168.50.194",
    [string]$ConfigDir = ".\logs\pcm-manual",
    [string]$RaopKeyFile = "",
    [int]$RunSeconds = 90,
    [switch]$SkipBuild,
    [switch]$SkipSummary,
    [switch]$StopExisting,
    [switch]$UseArtifactsOutput
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $repo ".dotnet\dotnet.exe"
$project = Join-Path $repo "src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj"
$artifactsOutDir = Join-Path $repo "artifacts\poc-pcm"
$defaultOutDir = Join-Path $repo "src\WinAirReceiver.Poc\bin\Debug\net10.0"
$outDir = if ($UseArtifactsOutput) { $artifactsOutDir } else { $defaultOutDir }
$exe = Join-Path $outDir "WinAirReceiver.Poc.exe"
$summarizer = Join-Path $repo "scripts\week3-summarize-pcm-logs.ps1"

function Get-TcpPortOwners {
    param(
        [string]$Address,
        [int]$Port
    )

    $addressMatches = @($Address, "0.0.0.0", "::", "::0")
    try {
        $connections = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction Stop)
        $owners = @($connections |
            Where-Object { $addressMatches -contains $_.LocalAddress } |
            ForEach-Object {
                $process = Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue
                [pscustomobject]@{
                    LocalAddress = $_.LocalAddress
                    LocalPort = $_.LocalPort
                    ProcessId = $_.OwningProcess
                    ProcessName = $process.ProcessName
                    Path = $process.Path
                }
            })

        if ($owners.Count -gt 0) {
            return $owners
        }
    } catch {
    }

    return @(netstat -ano -p tcp |
        ForEach-Object {
            if ($_ -notmatch '^\s*TCP\s+(.+?):(\d+)\s+\S+\s+LISTENING\s+(\d+)\s*$') {
                return
            }

            $localAddress = $matches[1].Trim('[', ']')
            $localPort = [int]$matches[2]
            $processId = [int]$matches[3]
            if ($localPort -ne $Port -or ($addressMatches -notcontains $localAddress)) {
                return
            }

            $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
            [pscustomobject]@{
                LocalAddress = $localAddress
                LocalPort = $localPort
                ProcessId = $processId
                ProcessName = $process.ProcessName
                Path = $process.Path
            }
        })
}

function Write-TcpPortOwners {
    param(
        [object[]]$Owners
    )

    if ($Owners.Count -eq 0) {
        Write-Host "No listening process details were available for the port."
        return
    }

    Write-Host "Listening process details:"
    foreach ($owner in $Owners) {
        Write-Host "  PID $($owner.ProcessId) $($owner.ProcessName) $($owner.LocalAddress):$($owner.LocalPort) $($owner.Path)"
    }
}

function Stop-ExistingWinAirReceiver {
    param(
        [object[]]$Owners
    )

    $stopped = 0
    $repoRoot = (Resolve-Path -LiteralPath $repo).Path
    foreach ($owner in ($Owners | Sort-Object ProcessId -Unique)) {
        if ($owner.ProcessName -ne "WinAirReceiver.Poc" -or -not $owner.Path) {
            Write-Host "Not stopping PID $($owner.ProcessId): process is not WinAirReceiver.Poc."
            continue
        }

        if (-not $owner.Path.StartsWith($repoRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            Write-Host "Not stopping PID $($owner.ProcessId): process path is outside this repository."
            continue
        }

        Write-Host "Stopping existing WinAirReceiver.Poc PID $($owner.ProcessId)."
        Stop-Process -Id $owner.ProcessId -ErrorAction Stop
        $stopped++
    }

    return $stopped
}

function Test-TcpPortAvailable {
    param(
        [string]$Address,
        [int]$Port
    )

    $listener = $null
    try {
        $ipAddress = [System.Net.IPAddress]::Parse($Address)
        $listener = [System.Net.Sockets.TcpListener]::new($ipAddress, $Port)
        $listener.Start()
        return $true
    } catch {
        Write-Host "RTSP port is not available on ${Address}:${Port}."
        Write-TcpPortOwners -Owners (Get-TcpPortOwners -Address $Address -Port $Port)
        Write-Host "Stop the existing PoC process, pass -StopExisting, or choose another -RtspPort."
        return $false
    } finally {
        if ($listener) {
            $listener.Stop()
        }
    }
}

if (-not (Test-Path -LiteralPath $dotnet)) {
    throw "Local .NET SDK not found at $dotnet. See docs/build.md."
}

$env:DOTNET_ROOT = Join-Path $repo ".dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"

if (-not $RaopKeyFile) {
    $defaultKey = Join-Path $repo ".secrets\raop-key.b64"
    if (Test-Path -LiteralPath $defaultKey) {
        $RaopKeyFile = $defaultKey
    }
}

$resolvedConfigDir = if ([System.IO.Path]::IsPathRooted($ConfigDir)) { $ConfigDir } else { Join-Path $repo $ConfigDir }
New-Item -ItemType Directory -Force -Path $resolvedConfigDir | Out-Null

if (-not (Test-TcpPortAvailable -Address $Interface -Port $RtspPort)) {
    if (-not $StopExisting) {
        exit 2
    }

    $owners = Get-TcpPortOwners -Address $Interface -Port $RtspPort
    $stopped = Stop-ExistingWinAirReceiver -Owners $owners
    if ($stopped -eq 0) {
        Write-Host "No matching WinAirReceiver.Poc process was stopped."
        exit 2
    }

    Start-Sleep -Milliseconds 500
    if (-not (Test-TcpPortAvailable -Address $Interface -Port $RtspPort)) {
        exit 2
    }
}

if (-not $SkipBuild) {
    if ($UseArtifactsOutput) {
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
        $outDirProperty = $outDir.TrimEnd('\') + '\'
        & $dotnet build $project "-p:OutDir=$outDirProperty"
    } else {
        & $dotnet build $project
    }

    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (-not (Test-Path -LiteralPath $exe)) {
    throw "PoC executable not found at $exe. Re-run without -SkipBuild."
}

Write-Host "Starting WinAirReceiver Week3 PCM diagnostic PoC"
Write-Host "Receiver: $Name"
Write-Host "Interface: $Interface"
Write-Host "RTSP port: $RtspPort"
Write-Host "RAOP key: $(if ($RaopKeyFile) { 'configured' } else { 'not configured' })"
Write-Host "Executable: $exe"
Write-Host "Logs: $resolvedConfigDir"
Write-Host "Duration: $(if ($RunSeconds -gt 0) { "$RunSeconds seconds" } else { 'until Ctrl+C' })"
Write-Host "Connect from iPhone Control Center / Now Playing audio output and play audio while this process is running."
Write-Host "Do not use AirDrop. A successful AirPlay audio route should stop playback from the iPhone speaker and log client_connected."

$argsList = @(
    "--name", $Name,
    "--rtsp-port", $RtspPort.ToString(),
    "--interface", $Interface,
    "--config-dir", $resolvedConfigDir
)

if ($RaopKeyFile) {
    $argsList += @("--raop-key-file", $RaopKeyFile)
}

if ($RunSeconds -gt 0) {
    $argsList += @("--run-seconds", $RunSeconds.ToString())
}

& $exe @argsList
$pocExitCode = $LASTEXITCODE

if ($pocExitCode -ne 0) {
    Write-Host "PoC exited with code $pocExitCode."
}

if (-not $SkipSummary) {
    Write-Host ""
    & $summarizer -LogDir $resolvedConfigDir
    $summaryExitCode = $LASTEXITCODE
    if ($summaryExitCode -ne 0) {
        exit $summaryExitCode
    }
}

exit $pocExitCode
