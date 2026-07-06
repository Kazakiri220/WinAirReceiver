# P1 Week 3 Status

## Scope

P1-W3 adds diagnostics and troubleshooting support to the Windows tray host before manual tray-host validation:

- Diagnostics view.
- Log export.
- Basic network/firewall troubleshooting hints.
- Manual tray-host iPhone lifecycle validation.

## Implemented

- Added a tray menu entry for `Diagnostics...`.
- Added a diagnostics window with:
  - receiver state
  - receiver name
  - RTSP port
  - selected/configured network interface
  - data folder and settings path
  - current log path
  - RAOP key configured status without exposing key material
  - audio output mode and active output devices
  - recent WinAirReceiver JSONL logs
  - troubleshooting hints
- Added diagnostics snapshot capture for network interfaces and WASAPI render devices.
- Added diagnostics export to a zip file containing:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `logs\winaireceiver-*.jsonl`
- The export does not include `.secrets` or RAOP key material.
- Fixed a manual-test failure where WASAPI render-device collection COM casting could surface as an unhandled diagnostics UI exception. Diagnostics and output-device menus now catch COM/cast failures, and device enumeration falls back to the current default render device when full collection enumeration is unavailable.
- Fixed a tray-host connection failure in local development runs by auto-detecting `.secrets\raop-key.b64` from the repository tree when no RAOP key file is already configured. The key path is used for Apple-Challenge/AES setup but key material is not printed or exported.

## Validation

- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore`
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c scripts\week5-lifecycle-smoke.cmd`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w3-verify\`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w3-diagnostics-fix\`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p1w3-diagnostics-fix2\`

## Manual Test Passed

- Command:

```cmd
cmd /c "cd /d G:\git repositories\WinAirReceiver && .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj"
```

- Data/export directory: `test_log(temp)`.
- Log: `test_log(temp)\winaireceiver-windows-20260706-200819.jsonl`.
- Diagnostics export: `test_log(temp)\winaireceiver-diagnostics-20260706-200851.zip`.
- User-observed result: test succeeded and diagnostics export was created.

Summary from the Windows tray-host log:

- RAOP key loaded: 1
- RAOP key not configured: 0
- Apple-Challenge responses created: 2
- Apple-Challenge missing responder: 0
- RTSP client connections: 2
- RTSP requests/responses: 52 / 52
- RTSP methods: OPTIONS, ANNOUNCE, SETUP, RECORD, SET_PARAMETER, FLUSH, TEARDOWN
- RAOP audio stream configured: 2
- sampled RTP data packets: 124
- PCM decoded packets: 96
- sampled playback accepted packets: 96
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

## Current Boundary

- Diagnostics/log-export code builds and manual tray-host validation passed.
- The previous manual failures are fixed:
  - `raop_key_not_configured` causing `apple_challenge_missing_responder`
  - WASAPI COM collection cast exception in diagnostics
- Real output-device physical unplug/replug recovery is not exhaustively stress-tested; keep it as a residual risk for later broader release validation.
- P1-W3 is complete enough to proceed to P1-W4 release packaging.
