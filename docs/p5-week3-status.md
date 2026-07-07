# P5 Week 3 Status

## Scope

P5-W3 is the published-exe iPhone playback regression pass:

- Run the published `WinAirReceiver.Windows.exe` from an isolated release artifacts directory.
- Use a dedicated config/log directory.
- Connect from a real iPhone over the default IPv4 AirPlay path.
- Play real media, exercise metadata/artwork/progress/volume, and export diagnostics.
- Summarize the resulting JSONL log and fail on decode/playback/RTSP/RTP receiver regressions.

## Implemented

- Added `scripts\p5w3-iphone-playback-regression.ps1`.
- Added `scripts\p5w3-iphone-playback-regression.cmd`.
- Added normal tray-host support for `--config-dir <path>` so manual release regression logs can be isolated from `%APPDATA%\WinAirReceiver`.
- The P5-W3 script:
  - Publishes `WinAirReceiver.Windows.exe` unless `-SkipPublish` is used.
  - Runs the published exe with a dedicated config/log directory.
  - Waits for the user to exit the tray app.
  - Summarizes the latest `winaireceiver-*.jsonl` log.
  - Writes `iphone-playback-regression-summary.txt` and `iphone-playback-regression.txt`.
  - Checks for Apple-Challenge response, RAOP decrypt-ready session, RTSP `SETUP`/`RECORD`, decoded PCM, accepted playback, Now Playing evidence, and absence of decode/playback/RTSP/RTP receiver failures.

## Validation

- `cmd /c scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PrepareOnly -PublishDir artifacts\p5w2-fresh-machine-smoke\release\win-x64 -ArtifactsDir artifacts\p5w3-iphone-playback-regression`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore`
- `cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly`
- `cmd /c scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PublishDir "G:\git repositories\WinAirReceiver\artifacts\p5w3-iphone-playback-regression\release\win-x64" -ArtifactsDir "G:\git repositories\WinAirReceiver\artifacts\p5w3-iphone-playback-regression"`

## Result

- Harness prepare-only check: PASS
- Windows project build: PASS
- Full P5-W3 publish prepare check: PASS
- Prepared published exe: `artifacts\p5w3-iphone-playback-regression\release\win-x64\WinAirReceiver.Windows.exe`
- Prepared config/log directory: `artifacts\p5w3-iphone-playback-regression\config`
- Published-exe iPhone playback regression: PASS
- Manifest: `artifacts\p5w3-iphone-playback-regression\iphone-playback-regression.txt`
- Summary: `artifacts\p5w3-iphone-playback-regression\iphone-playback-regression-summary.txt`
- Log: `artifacts\p5w3-iphone-playback-regression\config\winaireceiver-windows-20260708-001641.jsonl`
- Diagnostics export: `artifacts\p5w3-iphone-playback-regression\config\winaireceiver-diagnostics-20260708-001729.zip`
- Diagnostics zip contains:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`
  - `remote-control.json`
  - `logs/winaireceiver-windows-20260708-001641.jsonl`

Summary from the published-exe iPhone run:

- Events: 283
- RTSP client connections: 1
- Apple-Challenge responses: 1
- RAOP decrypt-ready sessions: 1
- Successful playback sessions: 1
- Sampled RTP data packets: 71
- PCM decoded packets: 71
- Sampled playback accepted packets: 71
- PCM decode errors: 0
- ALAC header errors: 0
- Playback write problems: 0
- Playback reset failures: 0
- RTSP read failures: 0
- RTP receiver failures: 0
- Receiver failures: 0
- Now Playing metadata events: 4
- Distinct tracks with title: 2
- Artwork image events: 2
- Progress events: 3
- Volume events: 20
- Empty metadata events: 0
- Metadata parse failures: 0
- RTSP methods observed: `OPTIONS`, `ANNOUNCE`, `SETUP`, `RECORD`, `SET_PARAMETER`, `FLUSH`

Distinct tracks observed:

- `IRIS OUT` / `Kenshi Yonezu` / `IRIS OUT`
- `JANE DOE` / `Kenshi Yonezu/Hikaru Utada` / `JANE DOE`

## Current Boundary

- The published-exe iPhone playback regression item is complete.
- The run validated the default IPv4 path with the current local RAOP key development setup.
- Final user-facing release notes and known-issues review remain the next P5 task.
