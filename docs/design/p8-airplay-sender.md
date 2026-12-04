# P8 — AirPlay Sender (0.4)

Goal: reverse the data flow — capture the Windows system mix (or one app) and stream it to an
AirPlay/RAOP speaker or another WinAirReceiver. This is the largest single feature on the roadmap;
the only genuinely hard part is the **timing/sync channel**, and the plan de-risks it by targeting
our own receiver first (both ends instrumented).

Order:

1. [P8.1 WASAPI loopback capture](#p81-wasapi-loopback-capture).
2. [P8.2 RAOP sender MVP → self-target](#p82-raop-sender-mvp--self-target).
3. [P8.3 Interop ladder + encryption](#p83-interop-ladder--encryption).
4. [P8.4 MQTT event publishing](#p84-mqtt-event-publishing) — independent gap-filler.

Read `docs/design/README.md` first. Reuse aggressively: mDNS browse/parse, RTSP message layer, the
AES primitives, and the ALAC frame *understanding* are all already in `Core`. The receiver's JSONL
metrics (P7.5) are the sender's debugging oracle.

Note the asset inventory before starting — most of a sender already exists in the receiver:

| Need | Reuse from receiver |
| --- | --- |
| Find speakers (`_raop._tcp`) | `Mdns/DnsPacketReader` + the DACP resolver already browse+parse mDNS. |
| RTSP client messages | `Rtsp/RtspMessageReader`/`Writer` — same wire format, other direction. |
| ALAC "encode" | Uncompressed **escape frames**: wrap PCM, no real ALAC encoder needed. The decoder already models this frame type. |
| Audio encryption | AES-CBC + RSA-OAEP primitives exist; MVP skips encryption entirely. |
| System audio | WASAPI COM interop mirrors the existing render sink. |

---

## P8.1 WASAPI loopback capture

### What

Capture the audio Windows is already playing (the render mix) as PCM, to feed the sender.

### Where

- `src/WinAirReceiver.Core/Audio/IPcmAudioSource.cs` — the mirror of `IPcmAudioSink`. Core contract,
  yields PCM frames + format. **Shape it as a generic audio source, not "the system mix"** — MVP has
  one implementation (system-mix loopback), and per-app loopback later becomes an *added*
  implementation behind the same interface, not a refactor (confirmed scope, implementation-guidance.md).
- `src/WinAirReceiver.Windows/Audio/WasapiLoopbackAudioSource.cs` — WASAPI implementation, same COM
  interop style as `WasapiSharedAudioSink` (single-lock, `FinalReleaseComObject` lifecycle).

### Approach

- **System mix:** `IAudioClient.Initialize` on the **render** endpoint with
  `AUDCLNT_STREAMFLAGS_LOOPBACK`, then `IAudioCaptureClient.GetBuffer` pulls the played mix. This is
  the exact mirror of the existing render path — reuse the device enumeration / activation code.
- **Per-app (polish, not MVP):** `ActivateAudioInterfaceAsync` with `AUDIOCLIENT_ACTIVATION_PARAMS`
  `ActivationType = PROCESS_LOOPBACK` + a target PID and include/exclude tree (Win10 2004+). More
  complex; ship system-mix first.
- **Format & resampling — the real work here.** The render endpoint mix is typically 32-bit float at
  **48 kHz**; RAOP wants **44.1 kHz / 16-bit / stereo**. 48→44.1 is a non-integer resample and
  quality matters. Options:
  - **MF Resampler DMO/MFT** (`CLSID_CResamplerMediaObject`) via COM — built into Windows, zero-dep,
    good quality. **Recommended.** Wrap it in `Audio/AudioResampler.cs` (host).
  - Hand-rolled polyphase/sinc — possible and auditable but the most avoidable place to hand-roll DSP.
  - "Just open at 44.1k" — **won't work** in shared mode; shared mode is fixed to the endpoint mix
    format. Don't rely on it.
  - Then float→int16 with dither (simple TPDF dither) and clamp.
- **Silence handling (subtle, breaks timing if ignored):** during silence, loopback returns *no*
  packets / flags `AUDCLNT_BUFFERFLAGS_SILENT`. The RAOP sender clock must keep advancing, so the
  source must **emit silence frames** to keep the stream continuous — otherwise the receiver's clock
  starves and audio hitches when playback resumes. Generate silence to fill the gap based on elapsed
  time.

### Notes

- Capture at the device clock; expose the source's real sample rate/format so the sender knows the
  cadence.
- COM lifetime + exception isolation exactly like the render sink — a device unplug mid-capture must
  degrade, not crash (the receiver's device-change recovery is the model).
- The MVP source is system-mix loopback only. Per-app capture is deferred, but `IPcmAudioSource`
  stays generic so adding per-app capture later is a second implementation rather than a refactor.

### Testing

- Resampler + float→int16 + dither/clamp are pure DSP → unit-test with known signals (assert
  frequency preserved within tolerance, no clipping, correct output length for 48→44.1).
- Silence-fill logic: feed a gap, assert continuous timestamped output.
- Live capture is manual smoke: run `scripts/p8-loopback-smoke.cmd` while local audio is playing;
  it requires a continuous half-second capture with internally consistent format, byte count, and
  device-frame positions.

---

## P8.2 RAOP sender MVP → self-target

### What

A RAOP client that discovers a receiver, negotiates a session, and streams captured PCM to it.
**First target: our own receiver**, unencrypted, uncompressed frames — because both ends are ours and
fully logged, turning "debug by ear" into "read the receiver's JSONL."

### Where

- `src/WinAirReceiver.Core/Sender/` — new namespace:
  - `RaopSenderClient.cs` — RTSP client state machine.
  - `RaopSenderSession.cs` — session state (keys/iv/ports/seq/timestamps).
  - `RtpAudioSender.cs` — packetize + send audio on the data port.
  - `RaopTimingChannel.cs` — the sync/timing UDP channels (**the hard part**).
  - `SenderTargets.cs` — mDNS `_raop._tcp` browse → discovered-target list.
- Host: a tray "Cast to…" menu listing discovered targets, wiring `IPcmAudioSource` →
  `RaopSenderClient`.

### RTSP client sequence (mirror of what the receiver handles)

1. `OPTIONS` (+ Apple-Challenge if targeting real hardware; skip for self/shairport MVP).
2. `ANNOUNCE` with SDP: the `m=audio`, `a=rtpmap`, `a=fmtp:96 <frames> 0 16 40 10 14 2 255 0 0 44100`
   line (reuse `RaopFmtp` formatting), and — when encrypting — `a=rsaaeskey:` / `a=aesiv:`. MVP
   unencrypted: omit the key attributes (our receiver + shairport accept unencrypted).
3. `SETUP` → parse the server's `Transport` for `server_port` / `control_port` / `timing_port`
   (the receiver's `HandleSetup` emits exactly these).
4. `RECORD` (send `RTP-Info` with initial `seq`/`rtptime`); receiver replies `Audio-Latency: 6174`
   — **parse and use that latency to size the pre-buffer**. If a target omits the header, use a
   fallback of 11025 samples and log a warning; do not fail interop solely for the missing header.
5. `SET_PARAMETER volume:` as needed; `FLUSH` on pause; `TEARDOWN` on stop.

### Audio path

- Packetize PCM into RTP with the RAOP payload type; use **uncompressed ALAC escape frames** (the
  decoder already understands them — no ALAC encoder). Fixed frames-per-packet (352 is the AirPlay
  norm; matches the receiver's default fmtp).
- Sequence numbers monotonic; RTP timestamp advances by frames-per-packet; SSRC fixed per session.
- **Pace to the capture clock**, pre-buffering to the receiver's advertised latency. Don't send
  faster than real time (floods the receiver buffer) or slower (starves it).

### The timing/sync channel — the one hard problem

RAOP keeps sender and receiver clocks aligned via two UDP side channels negotiated in SETUP:

- **Timing channel:** the receiver may send timing *requests*; the sender replies with its clock
  (NTP-style timestamps) so the receiver can estimate offset/round-trip.
- **Sync/control channel:** the sender periodically sends *sync* packets (current RTP timestamp
  paired with an NTP time + the "latency" offset) so the receiver knows when a given sample should
  play.

Use a sender clock backed by `Stopwatch` anchored to one UTC→NTP reading at session start. Pure wall
clock can jump when Windows time is corrected; pure monotonic time lacks an NTP epoch. RTP timestamps
advance by sample count independently of wall time.

Timing packet encoders are pure and byte-tested. Before widening beyond self-target, cross-check the
hand-written byte vectors against Wireshark captures and permitted reference comments. If the capture
disagrees with this document, stop and open a new guidance request rather than locally revising the
wire layout.

Getting the cadence, timestamp math, and initial latency right is what separates "plays cleanly"
from "stutters/drifts." **De-risking plan:**

1. Implement against **our own receiver** and read its P7.5 metrics (buffer occupancy, underruns,
   jitter) as the correctness signal — no guessing by ear.
2. Send the first sync immediately with marker, then run sync from an independent timer at 1 Hz. Do
   not tie sync to the audio-send loop; a stalled audio loop must not also stall clock alignment.
   Increase cadence to 2-3 Hz only if receiver metrics show monotonic buffer drift or underruns.
3. Only then move to shairport-sync (open source, verbose logs) and finally hardware.

Retransmit (`0x55` requests / `0x56` replies) is not in the self-target MVP. Log received retransmit
requests. Add a recent-packet ring buffer once the target is over Wi-Fi or physical hardware; it is
not mandatory for same-host or wired self/shairport tests.

### Security notes

- The sender is *originating* traffic, not parsing hostile input, so the receiver-side threat model
  is lighter here — but responses from a *target* are still untrusted: parse the `Transport` header,
  timing replies, etc. with the same validate-then-parse discipline (a malicious "speaker" on the LAN
  could send hostile RTSP responses).
- No key material in logs, as always.

### Testing

- SDP/`fmtp` formatting, RTP packetization, sequence/timestamp advancement, escape-frame wrapping →
  pure, unit-testable (assert bytes).
- **Loopback round-trip test:** stand up an in-process `RtspServer` (receiver) and point
  `RaopSenderClient` at it (the integration test harness already spins receivers on loopback) →
  feed at least 2 seconds of known PCM (about 250 packets at 352 samples/packet) and assert the
  receiver observes exact byte-equal PCM, zero underruns, zero decode errors, and buffer occupancy not
  exhausted. Uncompressed ALAC escape frames are a lossless PCM wrapper; byte inequality is a bug.
- Timing math (offset/latency/sync-timestamp computation) → pure unit tests with a fake clock and
  exact byte assertions. Self-target tests assert the receiver's `6174` latency header is parsed and
  used.

### Confirmed MVP scope

- System-mix loopback only; per-app loopback is deferred.
- Fixed frames-per-packet value is 352 to match the receiver.

---

## P8.3 Interop ladder + encryption

Once self-target is clean, widen compatibility in steps — each step adds one variable:

1. **shairport-sync** as the target: open source, logs, unencrypted first then encrypted. Shakes out
   protocol-strictness differences our own receiver is too lenient to catch.
2. **AirPort Express / real hardware:** now Apple-Challenge in `OPTIONS`, and **encryption is
   expected**:
   - Generate a random AES key + IV per session.
   - RSA-OAEP-encrypt the AES key with the well-known RAOP **public** key (we already have the key
     material and RSA primitives), send as `rsaaeskey`; send IV as `aesiv`.
   - AES-CBC-encrypt the audio payload (primitives exist — `RaopAesCbcAudioDecryptor` is the inverse;
     add the encrypt direction).
3. Long-run **drift** validation (hours) and reconnect behavior.

Keep encryption behind a session capability flag so self/shairport unencrypted paths stay simple.

P8.3 retransmit servicing is part of the sender control channel. A request is accepted only when it
comes from the `control_port` endpoint negotiated in `SETUP` and is exactly the eight-byte AirTunes
range-request shape (`0x80 0xD5`, request sequence, first missing RTP sequence, packet count; all
multi-byte fields big-endian). The count must be non-zero and no larger than the fixed packet-history
capacity. Each available historical packet is returned on the control channel as `0x80 0xD6`, the
original RTP sequence number, then the complete original encoded/encrypted RTP packet. Missing
history entries are skipped and reported as counts; malformed, oversized, or wrong-endpoint requests
are logged and dropped at the per-message boundary without stopping the control loop. Do not
automatically regenerate or re-encrypt a packet for retransmission: the stored wire packet is the
source of truth.

The four-byte retransmit wrapper and request fields have automated exact-byte and UDP loopback tests,
but remain subject to the required Wireshark/reference-capture comparison. A real capture disagreement
must follow the guidance-request conflict process; it must not be silently normalized in code.

Use `scripts/p8-target-discovery-smoke.cmd` to enumerate `_raop._tcp` targets on eligible IPv4
interfaces without connecting or streaming. It prints only a control-character-sanitized display
name, address, RTSP port, and the advertised RSA-encryption capability. No discovered target is not a
pass for P8.3; shairport-sync/hardware and capture evidence are still required.

Implementation record (2026-07-14): encrypted self-target, packet-history, retransmit codec/control
loop, target-discovery tooling, and the related automated tests are green. A normal-permission LAN
scan found no external RAOP target, and the available WSL installation had no Linux distribution
ready for shairport-sync. The maintainer deferred external-target setup and long-run validation.
Resume from shairport-sync unencrypted, then encrypted, then hardware; archive the capture and
30-minute metrics before changing the roadmap checkbox or resolving guidance request 06.

Hardware validation ladder: self-target → shairport-sync verbose logs → hardware. "Stable buffer" for
release evidence means that over at least 30 minutes the receiver buffer moving average shows no
persistent upward or downward trend, remains within about +/-20% of the target-latency sample count,
and records zero underruns and zero resync log lines. Any RAOP speaker is acceptable for hardware
validation; AirPort Express is ideal but not required. Archive the receiver JSONL, a representative
Wireshark capture, and target device/model/result summary under release evidence.

---

## P8.4 MQTT event publishing

Independent of the sender; a gap-filler that can land in any milestone. Publishes lifecycle/now-
playing events (connect, disconnect, track change, volume) to an MQTT broker for Home Assistant etc.

### Approach

- **Hand-rolled MQTT 3.1.1 client, QoS 0 only** (`Core/Integration/MqttClient.cs`): CONNECT /
  PUBLISH / PINGREQ / DISCONNECT over `TcpClient`. Fire-and-forget events need no QoS 1/2, no
  persistence, no inbound subscription — this keeps it a few hundred lines and zero-dep. (MQTTnet is
  the NuGet alternative; do **not** pull it in for QoS0 publishing.)
- Map existing structured events → topics: `winaireceiver/<receiver>/state`,
  `.../nowplaying`, `.../volume`. Publish JSON payloads (the same redacted projection as the web
  status API — reuse it).
- Config: broker host/port, optional username/password (DPAPI for the password, like the AirPlay
  password), topic prefix. TLS optional — many local brokers are plaintext; note that adding TLS is
  just `SslStream` over the `TcpClient` if wanted.

### Notes

- Reconnect/backoff on broker drop; never let broker unavailability affect audio (fully out-of-band,
  best-effort, wide-catch + drop).
- Rate-limit/coalesce like the toast events — don't publish on every RTP volume tick.

### Testing

- MQTT packet encoding (CONNECT/PUBLISH variable-length header, topic/payload framing) → pure
  unit tests against the MQTT 3.1.1 wire format (byte-level assertions; the remaining-length
  varint encoding is the fiddly bit — test it explicitly).
- End-to-end against a fake in-process TCP server that accepts CONNECT and records PUBLISH frames.
