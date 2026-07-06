# P2 Week 2 Status

## Scope

P2-W2 polishes Now Playing surfacing and validation:

- Tray-visible current track state.
- Machine-readable diagnostics export evidence.
- Track-change validation across at least three songs.
- Responsive Now Playing UI during rapid updates.
- Useful diagnostics for missing, unsupported, or malformed metadata.

## Implemented

- Tray menu now includes a disabled `Now playing: ...` item.
- Tray tooltip uses the current track when title/artist/album metadata is available.
- Now Playing tray updates reuse the coalesced lightweight UI refresh path.
- Diagnostics export now includes `now-playing.json`.
  - Includes title, artist, album, genre, composer, progress, volume, artwork MIME type, artwork byte count, and artwork SHA-256.
  - Does not include artwork image bytes.
- Unsupported DMAP metadata with no recognized title/artist/album fields logs `now_playing_metadata_empty`.
- Malformed DMAP metadata logs `now_playing_metadata_parse_failed` and leaves the current Now Playing state unchanged.
- Added `scripts\p2w2-summarize-now-playing-logs.cmd` for manual log validation.
- Follow-up playback/session fixes after extended manual testing:
  - RTSP connections become the active playback session only after `SETUP`, so OPTIONS-only probe connections no longer reset or replace a live RTP playback session.
  - The last received AirPlay volume is retained and reapplied after `RECORD` and `FLUSH`, preventing reconnect/pause/track-change windows from briefly playing at full sink gain before the sender repeats volume state.
  - `audio_playback_volume_applied` logs when retained gain is restored.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2w2-build\`
- `cmd /c scripts\p2w2-summarize-now-playing-logs.cmd -LogFile "test_log(temp)\winaireceiver-windows-20260706-220135.jsonl"`
- `cmd /c .\.dotnet\dotnet.exe run --project .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -- --smoke --config-dir artifacts\p2w2-smoke`
- `cmd /c tar -tf artifacts\p2w2-smoke\winaireceiver-smoke-diagnostics.zip`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p2w2-verify\`
- `cmd /c scripts\p2w2-summarize-now-playing-logs.cmd -LogFile "test_log(temp)\winaireceiver-windows-20260706-225535.jsonl" -AllowMetadataProblems`
- `cmd /c .\.dotnet\dotnet.exe build .\src\WinAirReceiver.Windows\WinAirReceiver.Windows.csproj --no-restore -p:OutDir=artifacts\windows-p2-volume-session-fix-build\`
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\solution-p2-volume-session-fix-verify\`
- `cmd /c scripts\p2w2-summarize-now-playing-logs.cmd -LogFile "test_log(temp)\winaireceiver-windows-20260706-232703.jsonl" -AllowMetadataProblems`

## Manual Log Summary

Source log: `test_log(temp)\winaireceiver-windows-20260706-220135.jsonl`

- Result: PASS
- Now Playing metadata events: 19
- Distinct tracks with title: 9
- Artwork image events: 9
- Progress events: 10
- Volume events: 14
- Empty metadata events: 0
- Metadata parse failures: 0

Follow-up source log: `test_log(temp)\winaireceiver-windows-20260706-225535.jsonl`

- User reported smooth playback overall.
- User observed two follow-up issues before the fix:
  - Apple Music pause/resume or track changes could briefly become very loud until volume was adjusted.
  - After switching apps once, AirPlay still appeared connected but playback could not continue until disconnect/reconnect.
- Diagnostics export: `test_log(temp)\winaireceiver-diagnostics-20260706-230554.zip`
- Summary with `-AllowMetadataProblems`: PASS
- Distinct tracks with title: 10
- Artwork image events: 25
- Progress events: 41
- Volume events: 339
- Empty metadata events: 6, manually classified as sender/content state rather than parser failure.
- Metadata parse failures: 0
- Sampled RTP data packets: 578
- Sampled playback accepted packets: 578
- Sampled playback drops: 0
- Decode errors: 0
- Playback write problems: 0
- RTP/RTSP/WASAPI receiver failures: 0

Final follow-up retest source log: `test_log(temp)\winaireceiver-windows-20260706-232703.jsonl`

- User reported the issue appears resolved.
- Diagnostics export: `test_log(temp)\winaireceiver-diagnostics-20260706-232845.zip`
- Result: PASS
- Now Playing metadata events: 37
- Distinct tracks with title: 6
- Artwork image events: 16
- Progress events: 16
- Volume events: 98
- Empty metadata events: 0
- Metadata parse failures: 0
- Retained playback volume reapply events: 18
- Playback write problems: 0
- Active-session replacements: 0
- Decode errors: 0
- RTP/RTSP/WASAPI receiver failures: 0

## Smoke Result

- Result: PASS
- Result file: `artifacts\p2w2-smoke\smoke-result.txt`
- Diagnostics zip: `artifacts\p2w2-smoke\winaireceiver-smoke-diagnostics.zip`
- Zip entries confirmed:
  - `diagnostics-summary.txt`
  - `troubleshooting-hints.txt`
  - `settings-redacted.json`
  - `now-playing.json`

## Current Boundary

- P2 Playback Experience is complete enough to proceed to P3. The follow-up session/volume fix passed focused manual retest with real iPhone media.
- The default Windows build output can be locked when the tray app is still running; redirected `OutDir` builds remain the preferred verification path.
