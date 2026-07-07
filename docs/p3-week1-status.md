# P3 Week 1 Status

## Scope

P3-W1 adds basic DACP remote control for active AirPlay senders:

- Capture `DACP-ID` and `Active-Remote` from RTSP requests without logging their values.
- Keep DACP control ownership tied to the active `SETUP` playback session.
- Support tray commands for play/pause, previous, and next.
- Expose redacted control state in diagnostics and diagnostics export.

## Implemented

- Added Core `WinAirReceiver.Control` models and services.
- `RtspServer` now captures DACP headers and publishes them only after the RTSP session becomes the active playback session.
- OPTIONS-only probe connections can carry DACP headers but do not replace the current DACP control session.
- `DacpRemoteControlService` resolves the sender's matching `_dacp._tcp.local.` service on demand and sends DACP HTTP commands:
  - `playpause`
  - `previtem`
  - `nextitem`
- DACP HTTP requests include `Active-Remote`, but logs and diagnostics do not include the `Active-Remote` or `DACP-ID` values.
- Windows tray menu now includes `Remote control` with `Play/Pause`, `Previous`, and `Next` commands.
- Diagnostics window includes a `Remote Control` tab.
- Diagnostics export includes `remote-control.json` with redacted DACP state.
- PoC host captures and logs DACP session availability for manual validation.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p3w1-verify\`
- `cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\solution-p3w1-verify\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p3w1-smoke`
- `cmd /c tar -tf artifacts\p3w1-smoke\winaireceiver-smoke-diagnostics.zip`

## Smoke Result

- Result: PASS
- Diagnostics zip: `artifacts\p3w1-smoke\winaireceiver-smoke-diagnostics.zip`
- Zip entries confirmed:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`

## Current Boundary

- P3-W1 is implemented and automated-test/build/smoke validated.
- Real iPhone tray command behavior still needs manual validation with active playback because DACP endpoint discovery depends on the sender advertising `_dacp._tcp.local.` while the AirPlay route is active.
- A direct `dotnet run` Windows smoke attempt was blocked by an already-running `WinAirReceiver.Windows` process locking the default Debug output. The redirected `OutDir` build and local-dotnet DLL smoke path passed.
