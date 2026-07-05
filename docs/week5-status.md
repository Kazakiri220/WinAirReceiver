# Week 5 Status

## Scope

Week 5 is the remaining P0 lifecycle gate:

- Pause/resume passes at least three times.
- Disconnect/reconnect passes at least three times.
- Logs continue to distinguish RTP/AES/ALAC/PCM decode failures from output-device playback problems.

## Implemented

- Reset playback on non-TEARDOWN client disconnects with `audio_playback_reset` reason `disconnect`.
- Reset playback when a new active RTSP session replaces an old session with reason `session_replaced`.
- Added automated RTSP lifecycle coverage for:
  - RECORD, PAUSE, RECORD, FLUSH, TEARDOWN playback resets.
  - unexpected client disconnect playback reset.
  - active session replacement playback reset.
- Added Week 5 lifecycle scripts:
  - `scripts\week5-test.cmd`
  - `scripts\week5-summarize-lifecycle-logs.cmd`
  - `scripts\week5-lifecycle-smoke.cmd`
- The lifecycle summarizer now counts pause/resume only when a `PAUSE` or `FLUSH` is followed by accepted PCM playback in the same RTSP session.

## Validation

- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`
- `cmd /c scripts\week5-lifecycle-smoke.cmd`
- `cmd /c scripts\week5-test.cmd -Interface 127.0.0.1 -RtspPort 5062 -ConfigDir .\logs\week5-script-smoke -RunSeconds 1 -SkipBuild -SkipSummary -StopExisting`
- `cmd /c scripts\week5-summarize-lifecycle-logs.cmd -LogDir .\logs\week5-lifecycle`

## Manual Test Passed

- Command:

```cmd
scripts\week5-test.cmd -Interface 192.168.50.194 -ConfigDir .\logs\week5-lifecycle -RunSeconds 600 -StopExisting
```

- Log: `logs\week5-lifecycle\winaireceiver-poc-20260706-000850.jsonl`
- Local time: 2026-07-06 00:08 to 00:11.
- User-observed result: playback felt smooth.
- Lifecycle summarizer result: PASS.

Summary:

- RTSP client connections: 4
- RTSP client disconnects: 4
- RAOP decrypt-ready sessions: 4
- Sampled RTP data packets: 220
- PCM decoded packets: 220
- Sampled playback accepted packets: 220
- PCM decode errors: 0
- ALAC header errors: 0
- Playback write problems: 0
- Playback reset failures: 0
- RTSP read failures: 0
- RTP receiver failures: 0
- Successful playback sessions: 4
- Reconnect cycles inferred from successful sessions: 3
- Pause/resume cycles inferred from accepted PCM playback after `PAUSE` or `FLUSH`: 4

## Current Boundary

- Week 5 is complete.
- The roadmap item "Pause, resume, disconnect, and reconnect each pass at least three times" is complete.
