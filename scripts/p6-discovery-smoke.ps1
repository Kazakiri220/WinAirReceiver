param(
    [string]$ArtifactsDir = "",
    [switch]$NoRestore,
    [switch]$ApplyFirewallRepair
)

$ErrorActionPreference = "Stop"

function Invoke-Step {
    param(
        [string]$Name,
        [scriptblock]$Action
    )

    Write-Host ""
    Write-Host "==> $Name"
    & $Action
}

function Invoke-Process {
    param(
        [string]$FilePath,
        [string[]]$ArgumentList
    )

    Write-Host "$FilePath $($ArgumentList -join ' ')"
    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $FilePath $($ArgumentList -join ' ')"
    }
}

function Assert-UnderDirectory {
    param(
        [string]$Parent,
        [string]$Child
    )

    $parentFull = [System.IO.Path]::GetFullPath($Parent).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $childFull = [System.IO.Path]::GetFullPath($Child).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if (-not $childFull.StartsWith($parentFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to use path outside expected directory. Parent=$parentFull Child=$childFull"
    }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$artifactsRoot = Join-Path $repo "artifacts"
if (-not $ArtifactsDir) {
    $ArtifactsDir = Join-Path $artifactsRoot "p6-discovery-smoke"
}

Assert-UnderDirectory -Parent $artifactsRoot -Child $ArtifactsDir

$dotnet = Join-Path $repo ".dotnet\dotnet.exe"
if (-not (Test-Path -LiteralPath $dotnet)) {
    $dotnet = "dotnet"
}

$smokeConfigDir = Join-Path $ArtifactsDir "smoke-config"
$resultPath = Join-Path $smokeConfigDir "smoke-result.txt"
$diagnosticsZip = Join-Path $smokeConfigDir "winaireceiver-smoke-diagnostics.zip"
$manifestPath = Join-Path $ArtifactsDir "p6-discovery-smoke.txt"
$windowsHostTfm = "net10.0-windows10.0.19041.0"
$windowsOutputDir = Join-Path $repo "src\WinAirReceiver.Windows\bin\Debug\$windowsHostTfm"
$windowsExe = Join-Path $windowsOutputDir "WinAirReceiver.Windows.exe"
$windowsDll = Join-Path $windowsOutputDir "WinAirReceiver.Windows.dll"

if (Test-Path -LiteralPath $ArtifactsDir) {
    Remove-Item -LiteralPath $ArtifactsDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null

Write-Host "Skipping build. Run solution build before this script."

Invoke-Step "Windows discovery smoke" {
    if (-not (Test-Path -LiteralPath $windowsDll)) {
        throw "Windows assembly was not built: $windowsDll"
    }

    Invoke-Process -FilePath $dotnet -ArgumentList @(
        $windowsDll,
        "--smoke",
        "--config-dir",
        $smokeConfigDir
    )
}

Invoke-Step "Validate discovery smoke output" {
    if (-not (Test-Path -LiteralPath $resultPath)) {
        throw "Smoke result file was not created: $resultPath"
    }

    $result = Get-Content -LiteralPath $resultPath -Raw
    $requiredFragments = @(
        "PASS",
        "discoveryDiagnosisSmoke=True",
        "discoveryDiagnosisStoppedRtspBlocker=True",
        "discoveryDiagnosisFindingCount="
    )

    foreach ($fragment in $requiredFragments) {
        if ($result.IndexOf($fragment, [System.StringComparison]::Ordinal) -lt 0) {
            throw "Smoke result is missing required fragment: $fragment"
        }
    }

    if (-not (Test-Path -LiteralPath $diagnosticsZip)) {
        throw "Smoke diagnostics zip was not created: $diagnosticsZip"
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($diagnosticsZip)
    try {
        $hasDiscoveryEntry = $zip.Entries.FullName -contains "discovery-diagnosis.json"
    }
    finally {
        $zip.Dispose()
    }

    if (-not $hasDiscoveryEntry) {
        throw "Diagnostics zip is missing discovery-diagnosis.json"
    }

    Write-Host $result
}

if ($ApplyFirewallRepair) {
    Invoke-Step "Launch elevated firewall repair" {
        if (-not (Test-Path -LiteralPath $windowsExe)) {
            throw "Windows exe was not built: $windowsExe"
        }

        $arguments = @(
            $windowsDll,
            "--apply-firewall-rule",
            "--firewall-program",
            $windowsExe
        )
        Write-Host "$dotnet $($arguments -join ' ')"
        $process = Start-Process -FilePath $dotnet -ArgumentList $arguments -Verb RunAs -Wait -PassThru
        if ($process.ExitCode -ne 0) {
            throw "Elevated firewall repair failed with exit code $($process.ExitCode)."
        }
    }
}

$manualChecks = @(
    "Open the tray app, Diagnostics, then Check discovery.",
    "If firewall_rule_missing appears, click Repair firewall and accept UAC.",
    "Run this script again with -ApplyFirewallRepair only when you intentionally want to exercise the elevated path.",
    "Repeat the repair once; the Windows Firewall rule list should not gain duplicate rules for the same exe path."
)

$manifest = @(
    "PASS",
    "capturedAt=$([DateTimeOffset]::Now.ToString('O'))",
    "artifactsDir=$ArtifactsDir",
    "smokeConfigDir=$smokeConfigDir",
    "smokeResult=$resultPath",
    "diagnosticsZip=$diagnosticsZip",
    "applyFirewallRepair=$ApplyFirewallRepair",
    "manualChecks:",
    $manualChecks
)
$manifest | Set-Content -LiteralPath $manifestPath -Encoding ASCII

Write-Host ""
Write-Host "P6 discovery smoke PASS"
Write-Host "Manifest: $manifestPath"
