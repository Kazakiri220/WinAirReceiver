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
