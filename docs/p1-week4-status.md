# P1 Week 4 Status

## Scope

P1-W4 packages the Windows tray host as the first usable release artifact:

- Self-contained single-file Windows release exe.
- Release smoke test from the published executable path.

## Implemented

- Added a narrow `--smoke` mode to `WinAirReceiver.Windows.exe`.
  - Loads or creates settings from a supplied config directory.
  - Captures a diagnostics snapshot.
  - Exports a smoke diagnostics zip.
  - Writes `smoke-result.txt`.
  - Does not start mDNS, RTSP, RTP, or the tray UI.
- Added release scripts:
  - `scripts\p1w4-publish-windows.cmd`
  - `scripts\p1w4-release-smoke.cmd`
- Publish output defaults to `artifacts\release\win-x64`.
- Smoke output defaults to `artifacts\release-smoke\config`.

## Validation

- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p1w4-build2\`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c scripts\p1w4-publish-windows.cmd`
- `cmd /c scripts\p1w4-release-smoke.cmd`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w4-verify\`

## Release Artifact

- Published exe: `artifacts\release\win-x64\WinAirReceiver.Windows.exe`
- Size: 51,746,013 bytes
- Publish output includes PDB symbol files, but no `WinAirReceiver*.dll` sidecars.
- The exe is self-contained and single-file for the managed application payload.

## Smoke Result

- Result: PASS
- Result file: `artifacts\release-smoke\config\smoke-result.txt`
- Diagnostics zip: `artifacts\release-smoke\config\winaireceiver-smoke-diagnostics.zip`
- Smoke summary:
  - state: `Stopped`
  - receiver name: `Windows AirPlay`
  - RTSP port: `5000`
  - network candidates: `9`
  - audio devices: `1`
  - RAOP key configured: `True`

## Manual Release Test Passed

- Published exe: `artifacts\release\win-x64\WinAirReceiver.Windows.exe`
- Data/export directory: `test_log(temp)`.
- Log: `test_log(temp)\winaireceiver-windows-20260706-202748.jsonl`.
- Diagnostics export: `test_log(temp)\winaireceiver-diagnostics-20260706-202945.zip`.
- User-observed result: published release manual test passed and logs exported successfully.

Summary from the published release log:

- RAOP key loaded: 1
- RAOP key not configured: 0
- Apple-Challenge responses created: 2
- Apple-Challenge missing responder: 0
- RTSP client connections/disconnects: 2 / 2
- RTSP requests/responses: 73 / 73
- RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH, TEARDOWN
- RAOP audio stream configured: 2
- sampled RTP data packets: 183
- PCM decoded packets: 148
- sampled playback accepted packets: 148
- PCM decode errors: 0
- ALAC header errors: 0
- playback write problems: 0
- WASAPI playback write failures: 0
- RTSP read failures: 0
- RTP receiver failures: 0

Diagnostics export contents:

- `diagnostics-summary.txt`
- `troubleshooting-hints.txt`
- `settings-redacted.json`
- `logs\winaireceiver-windows-20260706-195542.jsonl`
- `logs\winaireceiver-windows-20260706-195857.jsonl`
- `logs\winaireceiver-windows-20260706-195933.jsonl`
- `logs\winaireceiver-windows-20260706-200819.jsonl`
- `logs\winaireceiver-windows-20260706-202748.jsonl`

## Current Boundary

- P1-W4 is complete.
- P1 first usable release is complete enough to proceed to P2 playback experience work.
- Published executable iPhone playback and diagnostics export have been manually validated.
- Real output-device physical unplug/replug recovery remains a residual broader release-validation risk.
