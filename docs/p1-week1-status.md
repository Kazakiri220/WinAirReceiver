# P1 Week 1 Status

## Scope

P1-W1 starts the first usable Windows application shell without changing the proven PoC protocol path:

- Tray application host.
- Persistent Windows host settings.
- Default configuration/log directory under `%APPDATA%\WinAirReceiver`.
- First-run data folder selection.
- Start/stop receiver action.

## Implemented

- Replaced the template WinForms form with a tray `ApplicationContext`.
- The tray app auto-starts the receiver by default and exposes:
  - current status
  - start receiver
  - stop receiver
  - open data folder
  - open current log
  - change data folder
  - select/change local RAOP key file
  - exit
- Added settings persistence at `%APPDATA%\WinAirReceiver\settings.json`.
- Added Windows host JSONL logging with `winaireceiver-windows-*.jsonl` files in the selected data folder.
- Moved `WasapiSharedAudioSink` from the PoC project into Core `WinAirReceiver.Audio` so the PoC and Windows tray host share one WASAPI implementation.
- Kept existing PCM diagnostics and playback diagnostics unchanged.

## Validation

- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w1-verify\`

## Current Boundary

- P1-W1 code builds and automated Core tests pass.
- The tray app has not yet been manually validated with iPhone playback.
- P1-W2 should add receiver-name editing, output-device selection, follow-default behavior, and output-device reconnect handling.
