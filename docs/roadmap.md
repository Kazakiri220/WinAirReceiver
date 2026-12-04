# Roadmap

## Current Priority (2026-07-23)

**P9 bidirectional LAN file exchange is the active release-driving milestone.** It moves ahead of
the remaining P8.3 external RAOP sender qualification because file send/receive is the maintainer's
immediate product need and reuses the already verified P6 HTTP/upload foundation. P8's completed
preview work and numbering remain intact; shairport-sync/hardware/drift qualification resumes after
P9 or when a suitable external target and test window are available.

## P0: Proof of Concept Survival Line

- [ ] ShairportQt baseline test passes on the target network.
- [x] iPhone can discover WinAirReceiver.
- [x] RTSP/RAOP handshake succeeds.
- [x] RTP packets are received.
- [x] AES and ALAC pipeline produces PCM buffers.
- [x] WASAPI plays to the default Windows output device.
- [x] Playback remains stable for 10 minutes.
- [x] Pause, resume, disconnect, and reconnect each pass at least three times.
- [x] JSONL logs identify the failing stage when something breaks.

## P1: First Usable Release

### P1-W1: Tray Host and App Data Foundation

- [x] Tray application shell.
- [x] First-run configuration/log directory selection, default `%APPDATA%\WinAirReceiver`.
- [x] Start/stop receiver action.
- [x] Persist basic Windows host settings in `%APPDATA%\WinAirReceiver\settings.json`.
- [x] Select a local RAOP key file without logging key material.

### P1-W2: User Settings and Output Device Control

- [x] Receiver name setting.
- [x] Output device selection.
- [x] Follow default output device.
- [x] Device disconnect/reconnect handling.

### P1-W3: Diagnostics and Troubleshooting

- [x] Diagnostics view and log export.
- [x] Basic network/firewall troubleshooting hints.
- [x] Manual tray-host iPhone lifecycle validation.

### P1-W4: Release Packaging

- [x] Self-contained single-file release exe.
- [x] Release smoke test from the published executable path.

## P2: Playback Experience

### P2-W1: Now Playing Foundation

- [x] RTSP `SET_PARAMETER` preserves binary payloads for DMAP metadata and artwork.
- [x] Track title, artist, and album metadata are parsed from DMAP payloads.
- [x] Artwork payloads are retained for UI display without logging image bytes.
- [x] Duration and current position are parsed from AirPlay text parameters.
- [x] Volume and mute state are parsed and applied to playback gain.
- [x] Windows diagnostics show Now Playing text state and artwork preview.
- [x] Manual iPhone validation confirms metadata, artwork, progress, and volume/mute behavior with real media.

### P2-W2: Now Playing Polish

- [x] Tray tooltip/menu exposes concise current track state.
- [x] Diagnostics export includes enough Now Playing evidence to troubleshoot metadata issues.
- [x] Track-change behavior is validated across at least three songs.
- [x] Now Playing display remains responsive during track changes and rapid volume updates.
- [x] Missing/unsupported metadata payloads produce useful diagnostics without user-facing crashes.
- [x] Retained AirPlay volume is reapplied across pause/resume, flush, track-change, and reconnect playback windows.
- [x] Non-playback RTSP probe connections do not reset or replace an active RTP playback session.

## P3: Control and Security


- [x] DACP remote control: play/pause, previous, next.
- [x] Optional AirPlay password.
- [x] Authorization and password log redaction.
- [x] Configuration reset and migration.

## P4: Network Compatibility

- [x] mDNS IPv6/AAAA protocol groundwork.
- [x] mDNS IPv6 runtime socket selection groundwork.
- [x] App-level IPv6 interface selection and RTSP binding.
- [x] More complete multi-interface behavior.
- [x] Network-change recovery with active-playback restart suppression.
- [x] Replace temporary mDNS dependency with a focused implementation if needed.

## P5: Release Hardening

- [x] Release candidate verification script for tests, build, publish, smoke, diagnostics zip, and whitespace checks.
- [x] Fresh-machine release smoke on a Windows host without repository-local `.secrets`.
- [x] Manual published-exe iPhone playback regression pass.
- [x] Final user-facing release notes and known-issues review.

## P6: Files and First-Run Reliability (0.2)

**STATUS: IMPLEMENTATION COMPLETE (7/7 roadmap tasks)**

Priority order top to bottom. Technical framework:
[docs/design/p6-files-and-diagnostics.md](design/p6-files-and-diagnostics.md); confirmed rulings in
[docs/design/implementation-guidance.md](design/implementation-guidance.md).

**0.1.1 fast-follow — ship first (needs none of the new HTTP framework; biggest usability win):**

- [x] **Embed the well-known RAOP key as the built-in default;** keep the external key-file override;
  remove development key auto-detect. Removes the #1 first-run barrier.

**Then, in priority order:**

- [x] **Remaining 0.1.0 security carry-overs:** Digest nonce single-use; remove the Basic authentication
  branch; RTSP concurrent-connection cap; WinForms global exception handlers; settings-layer
  validation (receiver name/port); assembly version stamping.
- [x] **LAN file receive raw `PUT` upload MVP (hand-rolled HTTP/1.1):** `Content-Length` only,
  receive-folder policy, upload caps, and `_http._tcp.local.` mDNS advertisement.
- [x] **Discovery self-diagnosis with one-click firewall repair:** check firewall rule for the exe, UDP
  5353 conflicts, and subnet mismatch; offer to add the rule.
- [x] **Local web status page** riding the file-receive HTTP endpoint.
- [x] **LAN file receive multipart + browser upload** after parser review.
- [x] **Headless/portable mode documentation** for the CLI host (auto-login startup; note session-0 audio
  limitation).

## P7: Native Windows Experience (0.3)

Technical framework: [docs/design/p7-native-windows.md](design/p7-native-windows.md).

**STATUS: IMPLEMENTATION COMPLETE (5/5 roadmap tasks)**

- [x] Tray icon states and Now Playing window (artwork, progress, DACP controls). Dark mode remains
  deferred and is not a P7.1 MVP completion requirement.
- [x] WinRT interop bridge decision (Windows SDK projections) and implementation — shared foundation
  for toasts and SMTC.
- [x] Toast notifications for receiver fault and unexpected disconnect, with sender-connect as an
  opt-in preference.
- [x] SMTC integration: Now Playing in the system media overlay; hardware media keys mapped to DACP.
- [x] Diagnostics metrics visualization (packet loss, jitter, buffer state) — also the debugging oracle for P8.

Manual smoke evidence (2026-07-14): the published tray app started on Windows build 19045 without
the former ShellLink `InvalidCastException`; 70 artwork, 86 metadata, and 46 progress updates completed
without warnings or errors; GDI objects remained stable at 108 after the rapid-change pass. A DACP
endpoint-cache fix was then validated against a real iPhone: 59/59 commands returned HTTP 200 across
three playback sessions (3 mDNS resolutions followed by 56 cache hits). The follow-up native evidence
pass submitted 120 SMTC projections, including 109 playing projections with title and artist, and
mapped 19 physical media-key commands to 19 successful DACP HTTP 200 responses (8 next, 7 previous,
4 play/pause). Disconnect after 63.36 seconds submitted the expected unexpected-disconnect toast and
the user completed the corresponding visible overlay/toast smoke. The evidence log contained zero
warnings or errors.

## P8: AirPlay Sender (0.4 Preview)

Technical framework: [docs/design/p8-airplay-sender.md](design/p8-airplay-sender.md).

**STATUS: PREVIEW FOUNDATION IMPLEMENTED; EXTERNAL QUALIFICATION PAUSED WHILE P9 EXECUTES.**

- [x] WASAPI loopback capture of the system mix (per-app process loopback as a later polish).
- [x] RAOP sender MVP targeting WinAirReceiver itself: unencrypted session, uncompressed-ALAC framing, receiver-side JSONL as the debugging oracle.
- [ ] shairport-sync interop, then hardware receivers: encryption, timing/sync tuning, long-run drift validation.
- [x] MQTT event publishing (gap-filler; may land in any phase).

P8.3 progress recorded 2026-07-14: the automated foundation is in place — encrypted self-target
PCM, Apple-Challenge, timing/sync byte tests, bounded packet history, and `0x55` range-request to
`0x56` retransmit servicing with hostile-input and UDP control-loop coverage. A read-only RAOP target
discovery smoke command and mDNS QU-response handling are also implemented. The checkbox remains
open by maintainer decision: no external RAOP target was available on the LAN, and shairport-sync,
representative Wireshark/pcapng comparison, hardware playback, and the 30-minute drift run are
deferred until a suitable target and test window are available. Guidance request
`06-p8-sender-timing.md` therefore remains unresolved.

## P9: Bidirectional LAN File Exchange (0.4 Release Priority)

Technical framework:
[docs/design/p9-bidirectional-file-exchange.md](design/p9-bidirectional-file-exchange.md).
Canonical verification inventory: [docs/p9-test-matrix.md](p9-test-matrix.md).

**STATUS: W1/W2 foundations, focused W5 loopback hardening, and automated release checks are
verified; published resource, manual-device, and external-target evidence remain open before final
P9 qualification.**

P9 extends the implemented P6 phone/browser → PC receive path and adds temporary PC → phone/browser/
second-PC downloads. It is browser-based LAN exchange, not native AirDrop/AWDL. Only explicitly
selected files are shared; no directory browser or caller-supplied filesystem path is permitted.

### P9-W1: Domain and Security Foundation

Plan: [docs/p9-week1-plan.md](p9-week1-plan.md).

- [x] Core provider/snapshot/read-lease contracts contain no filesystem paths.
- [x] Cryptographic token/file-id/join-code generation and strict validation.
- [x] Bounded per-IP/global join limiter and exact route parser.
- [x] Secret route sanitization is wired before any `/x/{token}/...` request is logged.
- [x] Granular positive/hostile tests pass in the hand-written Core runner.

### P9-W2: Streaming HTTP Download

Plan: [docs/p9-week2-plan.md](p9-week2-plan.md).

- [x] `HttpResponse` supports an owned streaming body without regressing buffered P6 responses.
- [x] Full `GET`, metadata-equivalent `HEAD`, and one prefix/open/suffix Range are byte-correct.
- [x] Downloads use a fixed 128 KiB buffer, four-lease cap, and 30-second progress timeout.
- [x] `Content-Disposition`, Range arithmetic, response headers, aborts, and disposal are hostile-tested
  through the Core/loopback suite; published large/long-run behavior remains a W5 gate.
- [x] Existing raw PUT, multipart, status, artwork, and connection-cap tests remain green.

### P9-W3: Windows Coordinator and Exchange UX

Plan: [docs/p9-week3-plan.md](p9-week3-plan.md).

Implementation and Windows host-smoke evidence landed on 2026-08-21. The phase remains open until
the modeless UI and direct-URL manual/browser checks are run; no W3 roadmap checkbox is marked
complete from headless smoke alone.

- [ ] Tray-owned coordinator maps opaque ids only to files selected through `OpenFileDialog`.
- [ ] One ephemeral session supports start/replace/stop/expiry and changed-file detection.
- [ ] File Exchange submenu/form exposes safe names/sizes, URL, code, expiry, and receive controls.
- [ ] Receiver/network restart retains in-memory session and refreshes reachability/URL.
- [ ] Starting a temporary exchange enables only local web service, never permanent `/upload`.

### P9-W4: Bidirectional Integration and Real-Device Acceptance

Plan: [docs/p9-week4-plan.md](p9-week4-plan.md).

- [x] Rate-limited base-page join-code POST redirects to the direct token page without secret logs.
- [x] Token-authorized browser upload reuses the existing multipart reader and receive handler.
- [x] Temporary upload and persistent Shortcut `/upload` pass their automated independence matrix.
- [x] Dedicated P9 smoke harness passes loopback/preparation checks.
- [ ] Real iPhone Safari, iPhone Shortcut, and second-Windows-PC send/receive evidence passes.

The automated W4 slice landed on 2026-08-21. The W4 milestone remains open until the named manual
device, lifecycle, concurrency, and network evidence is collected; no completion claim is made from
headless smoke alone.

### P9-W5: Hardening and Release Qualification

Plan: [docs/p9-week5-plan.md](p9-week5-plan.md).

- [ ] Complete security/privacy review and every required P9 test-matrix row.
- [ ] Large/concurrent/stalled/aborted/long-run transfers demonstrate bounded stable resources.
- [ ] P6/P7/receiver and available P8 preview regression checks pass.
- [x] Automated single-file release, isolated fresh-machine smoke, and package audit pass.
- [ ] Published-exe device pass.
- [x] English/Chinese user docs, release notes, handoff, and completion records match verified behavior.

W5 automated evidence recorded 2026-08-21: Core and solution build passed with zero warnings;
P9 PrepareOnly, P5W1, P5W2, package audit, and P6 discovery smoke passed. P7 tray interaction,
P8 target discovery (no RAOP target was available), published long-run/concurrency, and all named
P9 browser/device rows remain open. P9 is not complete.

## Under Evaluation

- AirPlay 2 audio: deferred, not scheduled. Largest cost on the list for a small present-day benefit while the AirPlay 1 fallback stays healthy. Re-evaluate when any of: the annual iOS-beta regression (p5w3 against the June beta) shows AirPlay 1 fallback degradation; P8 sender timing work completes; sustained multiroom demand appears.

## Parked Backlog

Approved in principle, intentionally not scheduled:

- WAV recording of the received stream.
- Per-device latency offset and simple EQ.
- Multiple virtual receivers bound to different output devices.

Out of scope (see docs/decisions.md): AirPlay video/screen mirroring, native AirDrop (AWDL), Chromecast/Spotify Connect receivers, cloud relay.
