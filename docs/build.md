# Build

## Requirements

- .NET 10 SDK.
- Windows 10 or newer for the Windows host and WASAPI path.

This repository includes `global.json` pinned to SDK `10.0.100`. The SDK can be installed globally, or placed locally under `.dotnet/` in the repository root. `.dotnet/` is ignored by Git.

## Using Local SDK

```powershell
$repo = "G:\git repositories\WinAirReceiver"
$env:DOTNET_ROOT = Join-Path $repo ".dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
& "$env:DOTNET_ROOT\dotnet.exe" --list-sdks
```

## Restore and Build

```powershell
dotnet restore
dotnet build -c Debug
```

With local SDK:

```powershell
& ".\.dotnet\dotnet.exe" restore .\WinAirReceiver.sln
& ".\.dotnet\dotnet.exe" build .\WinAirReceiver.sln -c Debug --no-restore
```

## Run Smoke Tests

The initial test project is a lightweight console smoke runner with no external test framework dependency.

```powershell
& ".\.dotnet\dotnet.exe" run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

## Run PoC Host

```powershell
& ".\.dotnet\dotnet.exe" run --project .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj -- --name "Windows AirPlay" --rtsp-port 5000
```

## Publish PoC

```powershell
dotnet publish .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## Publish Windows Host

```powershell
dotnet publish .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

CMD wrapper:

```cmd
scripts\p1w4-publish-windows.cmd
scripts\p1w4-release-smoke.cmd
```

The default release output is `artifacts\release\win-x64\WinAirReceiver.Windows.exe`.

## P9 File Exchange Smoke

Run the automated P9 preflight from the repository root:

```cmd
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly
```

The default evidence is written to
`artifacts\p9-file-exchange-evidence\p9-file-exchange-smoke.txt`; the default isolated
single-file publish directory is `artifacts\p9-file-exchange-publish\win-x64`. To reuse an already
verified single-file publish, keep the artifact directory under `artifacts` and use an obvious
placeholder for its path:

```cmd
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly -SkipPublish -PublishDir <verified-publish-dir>
```

The full command is the explicit preflight that keeps the manual gate visible:

```cmd
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore
```

`-PrepareOnly` can report `PASS` for automated Core/build/publish/Windows-smoke/secret-scan
evidence, but it does not test phones or a second PC. A full run that skips real-device acceptance
writes `manualAcceptance=NOT_RUN` and is not a PASS or a release qualification. Do not convert that
status into a release claim.

## Release Candidate Verification

P5 release verification runs the Core smoke tests, redirected solution build, single-file Windows publish, smoke from the published executable, diagnostics zip content check, smoke-result field check, release file-shape check, and `git diff --check`.

```cmd
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

The default verification output is `artifacts\p5w1-release-verify\`, including `release-verification.txt`.

## Fresh-Machine Release Smoke

P5 fresh-machine-style smoke publishes the Windows host, copies only `WinAirReceiver.Windows.exe` into an isolated `%TEMP%` stage outside the repository tree, runs smoke with `--require-no-raop-key`, and verifies that no repository-local `.secrets` RAOP key was used.

```cmd
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

The default output is `artifacts\p5w2-fresh-machine-smoke\`, including `fresh-machine-smoke.txt`.

## Published-Exe iPhone Playback Regression

P5 published-exe playback regression is a manual iPhone pass wrapped by a repeatable script. The script publishes the Windows host, runs the published tray exe with an isolated config/log directory, waits for the tray app to exit, then summarizes the JSONL log.

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore
```

The default output is `artifacts\p5w3-iphone-playback-regression\`, including `iphone-playback-regression-summary.txt` and `iphone-playback-regression.txt` after the manual run exits.
