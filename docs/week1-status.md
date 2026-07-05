# Week 1 Status

Date: 2026-07-05
Status: passed manual iPhone AirPlay connection test

## Manual Test Evidence

Command:

```powershell
cd "G:\git repositories\WinAirReceiver"
.\scripts\week1-test.ps1
```

Observed environment:

- Selected Windows interface: WLAN, `192.168.50.194`
- iOS sender IP: `192.168.50.220`
- Receiver name: `Windows AirPlay`
- RTSP port: `5000`
- RAOP key: configured from `.secrets\raop-key.b64`
- `appleChallengeResponder`: `true`

Observed successful sequence:

```text
raop_key_loaded
mdns_started
mdns_announcement_sent
mdns_response_sent
client_connected
OPTIONS cseq=0
OPTIONS cseq=1
OPTIONS cseq=2
OPTIONS cseq=3 with Apple-Challenge
apple_challenge_response_created
OPTIONS response with Apple-Response
ANNOUNCE
announce_sdp: aesiv=true, rsaaeskey=true, sampleRate=44100, sampleSize=16, samplesPerFrame=352
SETUP
setup_transport: serverDataPort=61504, serverControlPort=61505, serverTimingPort=61506
RECORD
SET_PARAMETER
FLUSH
periodic OPTIONS keepalive
```

Week 1 acceptance result:

- iPhone discovers receiver: pass
- iPhone connects to receiver: pass
- Apple-Challenge compatibility: pass
- RTSP handshake reaches ANNOUNCE, SETUP, RECORD: pass
- Audio playback: not in Week 1 scope

## Current Technical State

Implemented:

- Minimal mDNS `_raop._tcp.local` publisher.
- RTSP parser/server for Week 1 handshake.
- RAOP Apple-Challenge response path using local key material loaded from ignored `.secrets/raop-key.b64`.
- SDP/fmtp logging for ANNOUNCE.
- Dynamic UDP port allocation and SETUP response.
- JSONL structured logs.
- Week 1 self-contained Windows exe under ignored `artifacts/week1-poc/win-x64/`.

Important local-only files:

- `.dotnet/`: local .NET SDK, ignored.
- `.secrets/raop-key.b64`: local RAOP key blob, ignored, must not be committed.
- `artifacts/`: generated release/smoke artifacts, ignored.
- `logs/`: generated JSONL logs, ignored.

## Next Engineering Step

Start Week 2: receive RTP packets on allocated UDP data/control/timing ports, log packet counts and first packet metadata, then proceed toward AES/ALAC/PCM/WASAPI playback.