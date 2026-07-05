# P1 Week 2 Status

## Scope

P1-W2 adds the user-facing settings needed before diagnostics and release packaging:

- Receiver name setting.
- Output device selection.
- Follow default output device.
- Output device disconnect/reconnect recovery behavior.

## Implemented

- Added `ReceiverOptions.AudioOutputDeviceId` and `ReceiverOptions.FollowDefaultAudioOutputDevice`.
- Added WASAPI output device enumeration in Core:
  - active render device list
  - friendly device names
  - current default render device detection
- Extended `WasapiSharedAudioSink` so it can:
  - use the current Windows default output device
  - use a selected output device by endpoint id
  - periodically detect default output device changes while following default
  - release and reinitialize WASAPI after write failures so playback can recover after device disconnect/reconnect
- Extended Windows settings persistence with receiver name and output device settings.
- Extended the tray menu with:
  - receiver-name editing
  - output-device menu
  - `Follow Windows default output device`
  - fixed active output-device selection
- The Windows host restarts the receiver when running settings are changed.

## Validation

- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c scripts\week5-lifecycle-smoke.cmd`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w2-verify\`

## Current Boundary

- P1-W2 code builds and automated Core/Week5 smoke tests pass.
- Receiver-name editing and output-device menus have not yet been manually exercised in the tray UI.
- Output-device switching and disconnect/reconnect recovery still need manual validation with real Windows devices and iPhone playback.
- P1-W3 should add diagnostics/log export/troubleshooting UI, then run tray-host manual lifecycle validation.
