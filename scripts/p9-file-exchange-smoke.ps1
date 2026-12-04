param(
    [string]$ArtifactsDir = "",
    [switch]$NoRestore,
    [switch]$PrepareOnly,
    [switch]$SkipPublish,
    [string]$PublishDir = ""
)

$ErrorActionPreference = "Stop"

function Assert-UnderDirectory {
    param(
        [string]$Parent,
        [string]$Child
    )

    $parentFull = [System.IO.Path]::GetFullPath($Parent).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $childFull = [System.IO.Path]::GetFullPath($Child).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if (-not $childFull.StartsWith($parentFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "The artifact directory must stay under the repository artifacts directory."
    }
}

function Invoke-QuietProcess {
    param(
        [string]$FilePath,
        [string[]]$ArgumentList,
        [string]$OutputPath = ""
    )

    if ($OutputPath) {
        & $FilePath @ArgumentList *> $OutputPath
    }
    else {
        & $FilePath @ArgumentList *> $null
    }
    if ($LASTEXITCODE -ne 0) {
        throw "P9 automated smoke command failed."
    }
}

function Assert-PublishDirectory {
    param(
        [string]$Path
    )

    $publishedExe = Join-Path $Path "WinAirReceiver.Windows.exe"
    if (-not (Test-Path -LiteralPath $publishedExe)) {
        throw "The supplied publish directory is not valid."
    }

    $managedDlls = @(Get-ChildItem -LiteralPath $Path -Filter "WinAirReceiver*.dll" -File -ErrorAction SilentlyContinue)
    if ($managedDlls.Count -gt 0) {
        throw "The supplied publish directory is not single-file."
    }
}

function Assert-PublishContentSafe {
    param(
        [string]$Path
    )

    $pathFull = [System.IO.Path]::GetFullPath($Path).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $files = @(Get-ChildItem -LiteralPath $Path -Recurse -File)
    $unexpected = @($files | Where-Object {
        $relativePath = $_.FullName.Substring($pathFull.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
        $_.Extension -notin @(".exe", ".pdb") -or
        $relativePath -match '(?i)(fixtures?|received|shared|settings|logs?|evidence|\.secrets|token|code|sidecars?)'
    })
    if ($unexpected.Count -gt 0) {
        throw "Published package contains unexpected or sensitive files: $($unexpected.FullName -join ', ')"
    }
}

function Write-SafeManifest {
    param(
        [string]$Path,
        [string]$Status,
        [string]$Mode,
        [int]$FixtureCount,
        [long]$FixtureBytes,
        [string]$CoreSmoke,
        [string]$Build,
        [string]$WindowsSmoke,
        [string]$PackageAudit,
        [string]$SecretScan,
        [string]$ManualAcceptance
    )

    @(
        $Status
        "mode=$Mode"
        "fixtureCount=$FixtureCount"
        "fixtureBytes=$FixtureBytes"
        "coreSmoke=$CoreSmoke"
        "solutionBuild=$Build"
        "windowsSmoke=$WindowsSmoke"
        "packageAudit=$PackageAudit"
        "secretScan=$SecretScan"
        "manualAcceptance=$ManualAcceptance"
    ) | Set-Content -LiteralPath $Path -Encoding ascii
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$artifactsRoot = Join-Path $repo "artifacts"
$publishDirSupplied = -not [string]::IsNullOrWhiteSpace($PublishDir)
if ($SkipPublish -and -not $publishDirSupplied) {
    throw "-SkipPublish requires -PublishDir."
}

if (-not $ArtifactsDir) {
    $ArtifactsDir = Join-Path $artifactsRoot "p9-file-exchange-evidence"
}
if (-not $publishDirSupplied) {
    $PublishDir = Join-Path $artifactsRoot "p9-file-exchange-publish\win-x64"
}

Assert-UnderDirectory -Parent $artifactsRoot -Child $ArtifactsDir
$artifactsDirFull = [System.IO.Path]::GetFullPath($ArtifactsDir).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
$publishDirFull = [System.IO.Path]::GetFullPath($PublishDir).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
$publishDirInsideArtifacts = $publishDirFull.Equals($artifactsDirFull, [System.StringComparison]::OrdinalIgnoreCase) -or $publishDirFull.StartsWith($artifactsDirFull + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)
if ($publishDirInsideArtifacts) {
    throw "-PublishDir must not be inside -ArtifactsDir."
}

if ($SkipPublish) {
    Assert-PublishDirectory -Path $PublishDir
    Assert-PublishContentSafe -Path $PublishDir
}

if (Test-Path -LiteralPath $ArtifactsDir) {
    Remove-Item -LiteralPath $ArtifactsDir -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null
$manifestPath = Join-Path $ArtifactsDir "p9-file-exchange-smoke.txt"
$fixtureRoot = Join-Path $ArtifactsDir "fixture-work"
$buildOutDir = "artifacts\p9w5-file-exchange-smoke"
$windowsBuildOutputDir = Join-Path $repo "src\WinAirReceiver.Windows\$buildOutDir"
$windowsBuildAssembly = Join-Path $windowsBuildOutputDir "WinAirReceiver.Windows.dll"
$windowsSmokeConfigDir = Join-Path $ArtifactsDir "windows-smoke-config"
$windowsSmokeConsolePath = Join-Path $ArtifactsDir "windows-smoke-console.txt"
$windowsSmokeResultPath = Join-Path $windowsSmokeConfigDir "smoke-result.txt"
$fixtureCount = 0
$fixtureBytes = [long]0
$coreSmokeStatus = "NOT_RUN"
$buildStatus = "NOT_RUN"
$windowsSmokeStatus = "FAIL"
$packageAuditStatus = "NOT_RUN"
$secretScanStatus = "NOT_RUN"

try {
    New-Item -ItemType Directory -Force -Path $fixtureRoot | Out-Null
    [byte[]]$largeFixture = New-Object byte[] (256 * 1024)
    for ($index = 0; $index -lt $largeFixture.Length; $index++) {
        $largeFixture[$index] = [byte]($index % 251)
    }
    $fixtureData = [System.Collections.Generic.List[byte[]]]::new()
    [void]$fixtureData.Add([System.Text.Encoding]::ASCII.GetBytes("P9 deterministic ASCII fixture`n"))
    [void]$fixtureData.Add([System.Text.Encoding]::UTF8.GetBytes("P9 Unicode fixture`n"))
    [void]$fixtureData.Add([byte[]]::new(0))
    [void]$fixtureData.Add($largeFixture)
    $fixtureNames = @(
        "ascii-fixture.txt"
        "unicode-共享.txt"
        "zero-fixture.bin"
        "large-fixture.bin"
    )
    $fixtureCount = $fixtureNames.Count
    for ($index = 0; $index -lt $fixtureData.Count; $index++) {
        [System.IO.File]::WriteAllBytes((Join-Path $fixtureRoot $fixtureNames[$index]), $fixtureData[$index])
    }

    $fixtureBytes = ($fixtureData | ForEach-Object { $_.LongLength } | Measure-Object -Sum).Sum
    $dotnet = Join-Path $repo ".dotnet\dotnet.exe"
    if (-not (Test-Path -LiteralPath $dotnet)) {
        $dotnet = "dotnet"
    }

    $noRestoreArgs = @()
    if ($NoRestore) {
        $noRestoreArgs += "--no-restore"
    }

    Invoke-QuietProcess -FilePath $dotnet -ArgumentList (@(
        "build",
        (Join-Path $repo "WinAirReceiver.sln")
    ) + $noRestoreArgs + @(
        "-p:OutDir=$buildOutDir"
    ))
    $buildStatus = "PASS"

    Invoke-QuietProcess -FilePath $dotnet -ArgumentList (@(
        "run",
        "--project",
        (Join-Path $repo "tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj")
    ) + $noRestoreArgs)
    $coreSmokeStatus = "PASS"

    if (-not $SkipPublish) {
        $publishArguments = @(
            "publish",
            (Join-Path $repo "src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj"),
            "-c", "Release",
            "-r", "win-x64",
            "--self-contained", "true"
        ) + $noRestoreArgs + @(
            "-o", $PublishDir,
            "-p:PublishSingleFile=true",
            "-p:IncludeNativeLibrariesForSelfExtract=true",
            "-p:EnableCompressionInSingleFile=true"
        )
        Invoke-QuietProcess -FilePath $dotnet -ArgumentList $publishArguments
        Assert-PublishDirectory -Path $PublishDir
        Assert-PublishContentSafe -Path $PublishDir
    }
    $packageAuditStatus = "PASS"

    New-Item -ItemType Directory -Force -Path $windowsSmokeConfigDir | Out-Null
    if (-not (Test-Path -LiteralPath $windowsBuildAssembly)) {
        throw "The W4 Windows build output is missing."
    }

    $windowsSmokeStatus = "FAIL"
    Invoke-QuietProcess -FilePath $dotnet -ArgumentList @(
        $windowsBuildAssembly,
        "--smoke",
        "--config-dir",
        $windowsSmokeConfigDir
    ) -OutputPath $windowsSmokeConsolePath
    if (-not (Test-Path -LiteralPath $windowsSmokeResultPath)) {
        throw "The Windows smoke result is missing."
    }

    $windowsSmokeResult = Get-Content -LiteralPath $windowsSmokeResultPath -Raw
    foreach ($requiredFragment in @(
        "fileExchangeSmoke=True",
        "fileExchangeUploadHandlerGate=True"
    )) {
        if ($windowsSmokeResult.IndexOf($requiredFragment, [System.StringComparison]::Ordinal) -lt 0) {
            throw "The Windows smoke result is missing a required W4 field."
        }
    }
    $windowsSmokeStatus = "PASS"

    $textFiles = @(Get-ChildItem -LiteralPath $ArtifactsDir -Recurse -File | Where-Object {
        $_.Extension -in @(".txt", ".json", ".log", ".jsonl", ".xml")
    })
    $fixtureFullPaths = @($fixtureNames | ForEach-Object { [System.IO.Path]::GetFullPath((Join-Path $fixtureRoot $_)) })
    $leak = $false
    foreach ($file in $textFiles) {
        $text = Get-Content -LiteralPath $file.FullName -Raw -ErrorAction Stop
        if ($null -eq $text) {
            $text = [string]::Empty
        }
        foreach ($fixtureName in $fixtureNames) {
            if ($text.IndexOf($fixtureName, [System.StringComparison]::Ordinal) -ge 0) {
                $leak = $true
            }
        }

        foreach ($fixturePath in $fixtureFullPaths) {
            if ($text.IndexOf($fixturePath, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $leak = $true
            }
        }

        if ($text -match '(?i)(?:/x/|\\x\\|join.?code\s*[:=]|direct.?token\s*[:=]|location\s*[:=].*/x/)') {
            $leak = $true
        }
    }

    $secretScanStatus = "PASS"

    if ($leak) {
        $secretScanStatus = "FAIL"
        Write-SafeManifest -Path $manifestPath -Status "FAIL" -Mode ($(if ($PrepareOnly) { "prepare-only" } else { "full" })) -FixtureCount $fixtureCount -FixtureBytes $fixtureBytes -CoreSmoke $coreSmokeStatus -Build $buildStatus -WindowsSmoke $windowsSmokeStatus -PackageAudit $packageAuditStatus -SecretScan $secretScanStatus -ManualAcceptance "NOT_RUN"
        throw "P9 smoke secret scan failed."
    }

    if ($PrepareOnly) {
        Write-SafeManifest -Path $manifestPath -Status "PASS" -Mode "prepare-only" -FixtureCount $fixtureCount -FixtureBytes $fixtureBytes -CoreSmoke $coreSmokeStatus -Build $buildStatus -WindowsSmoke $windowsSmokeStatus -PackageAudit $packageAuditStatus -SecretScan $secretScanStatus -ManualAcceptance "NOT_RUN"
        Write-Host "PASS P9-W5 prepare-only; manual device acceptance NOT_RUN."
        exit 0
    }

    Write-SafeManifest -Path $manifestPath -Status "NOT_RUN" -Mode "full" -FixtureCount $fixtureCount -FixtureBytes $fixtureBytes -CoreSmoke $coreSmokeStatus -Build $buildStatus -WindowsSmoke $windowsSmokeStatus -PackageAudit $packageAuditStatus -SecretScan $secretScanStatus -ManualAcceptance "NOT_RUN"
    Write-Host "NOT_RUN P9-W5 full smoke: real-device acceptance is required and was not run."
    exit 2
}
catch {
    if (-not (Test-Path -LiteralPath $manifestPath)) {
        Write-SafeManifest -Path $manifestPath -Status "FAIL" -Mode ($(if ($PrepareOnly) { "prepare-only" } else { "full" })) -FixtureCount $fixtureCount -FixtureBytes $fixtureBytes -CoreSmoke $coreSmokeStatus -Build $buildStatus -WindowsSmoke $windowsSmokeStatus -PackageAudit $packageAuditStatus -SecretScan $secretScanStatus -ManualAcceptance "NOT_RUN"
    }

    Write-Host "FAIL P9-W5 smoke."
    exit 2
}
