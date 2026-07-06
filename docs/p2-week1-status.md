# P2 Week 1 Status

## Scope

P2-W1 implements the Now Playing foundation for the Windows receiver:

- Track title, artist, album metadata.
- Artwork retention and diagnostics-window preview.
- Duration and current position.
- Volume and mute state, including playback gain application.

## Implemented

- Core added `WinAirReceiver.Playback` models and parsers:
  - `INowPlayingSink`
  - `NowPlayingState`
  - `NowPlayingMetadata`
  - `NowPlayingProgress`
  - `NowPlayingVolume`
  - `DmapTaggedMetadataParser`
  - `TextParametersParser`
- `RtspRequest` now preserves raw `BodyBytes` while keeping the existing UTF-8 `Body` helper for SDP/text paths.
- `RtspServer` now handles `SET_PARAMETER` payloads:
  - `text/parameters` for `volume`, `mute`/`muted`, and `progress`.
  - `application/x-dmap-tagged` for title, artist, album, genre, and composer.
  - `image/*` for artwork bytes.
- Artwork logs only include MIME type and byte count; image bytes are not written to JSONL logs.
- Parsed volume/mute is applied to `IPcmAudioSink.SetPlaybackVolume`.
- `WasapiSharedAudioSink` applies 16-bit PCM gain/mute before writing to WASAPI, leaving PCM decode diagnostics unchanged.
- Windows `ReceiverHost` implements `INowPlayingSink` and exposes a thread-safe `NowPlaying` snapshot.
- Diagnostics window now has a `Now Playing` tab with artwork preview and text state.
- Diagnostics summary/export includes Now Playing text fields and artwork summary.
- Follow-up after manual iPhone test:
  - Logs showed RTSP `SET_PARAMETER` to `now_playing_*` processing is already millisecond-level.
  - Diagnostics now uses a lightweight Now Playing refresh path instead of a full diagnostics capture on each metadata/volume update.
  - High-frequency Now Playing UI refresh events are coalesced so rapid volume changes do not queue stale UI work.
  - Artwork preview skips image re-decode when the artwork payload has not changed.
  - Follow-up user retest on 2026-07-06 reported a clear improvement and accepted the behavior as passed.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2w1-build\`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Poc\WinAirReceiver.Poc.csproj --no-restore -p:OutDir=artifacts\poc-p2w1-build\`
- `cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -- --smoke --config-dir artifacts\p2w1-smoke`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p2w1-verify\`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2-metadata-refresh-build\`
- Manual retest log after the refresh optimization: `test_log(temp)\winaireceiver-windows-20260706-220135.jsonl`

## Smoke Result

- Result: PASS
- Result file: `artifacts\p2w1-smoke\smoke-result.txt`
- Diagnostics zip: `artifacts\p2w1-smoke\winaireceiver-smoke-diagnostics.zip`
- Smoke summary:
  - state: `Stopped`
  - receiver name: `Windows AirPlay`
  - RTSP port: `5000`
  - network candidates: `9`
  - audio devices: `1`
  - RAOP key configured: `True`

## Current Boundary

- P2-W1 is implemented, automated-test validated, and manually validated with real iPhone media.
- The manual run exposed perceived seconds-level Diagnostics metadata delay; the follow-up UI refresh optimization is implemented, build validated, and user retested as clearly improved/passable.
- P2-W2 should polish tray surfacing, track-change behavior, and metadata diagnostics.
