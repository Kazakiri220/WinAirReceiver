# PoC Test Plan

The PoC is accepted only by real iPhone/iPad testing on a real Windows machine and local network. Unit tests are useful for parsers and buffering, but they do not replace a real AirPlay sender.

## Week 0: Baseline

Run ShairportQt on the same Windows machine and network before implementing the PoC.

Baseline must verify:

- iOS device can discover the receiver.
- The receiver can be selected from the AirPlay audio picker.
- Audio plays for 10 minutes.
- Pause/resume works.
- Disconnect/reconnect works.

If the baseline fails, pause implementation and diagnose environment first.

Likely causes:

- Windows Firewall blocks incoming TCP/UDP.
- Router or access point blocks mDNS or multicast.
- AP/client isolation is enabled.
- iPhone and Windows are not on the same layer-2 network.
- VPN or virtual network adapters interfere with interface selection.
- Windows output device is unavailable.

## Week 1: Discovery and RTSP

Success criteria:

- PoC publishes an IPv4 `_raop._tcp.local` service.
- iPhone sees the receiver name.
- PoC accepts RTSP TCP connection.
- OPTIONS, ANNOUNCE, SETUP, RECORD, FLUSH, TEARDOWN are logged by stage.
- Session replacement works when a second sender connects.

## Week 2: RTP and Crypto Diagnostics

Success criteria:

- RTP data/control/timing ports are dynamically allocated and logged.
- RTP packets are received from iPhone.
- Crypto stage reports success or precise failure.
- ALAC stage reports success or precise failure.

## Week 3: PCM Diagnostics

Success criteria:

- ALAC frames decode to PCM buffers.
- RTP data packet logs report PCM buffer shape: byte count, sample count, channel count, bit depth, byte order, and interleaving.
- RTP data packet logs report basic per-channel sample statistics.
- PCM sample bytes and key material are not logged.
- Live iPhone diagnostics are stable enough to proceed to playback.

## Week 4: Playback and Stability

Success criteria:

- PCM is written to WASAPI shared mode.
- Default output device plays audio.
- 10-minute continuous playback.
- Pause/resume passes at least three times.
- Disconnect/reconnect passes at least three times.
- Session replacement passes at least three times.
- Logs are sufficient to classify failure stage.

## Test Record Template

```text
Test ID:
Date:
iOS device:
iOS version:
Windows version:
Network: Wi-Fi / Ethernet / hotspot / router model if known
Player app: Apple Music / Spotify / Safari / other
Receiver version / commit:
Result: pass / fail
Failure stage: discovery / rtsp / rtp / crypto / alac / audio / session / environment
Logs:
Notes:
```

## Wireshark Filters

```text
mdns || tcp.port == 5000 || udp
```

More focused filters after port allocation:

```text
udp.port == 5353
tcp.port == 5000
ip.addr == <iphone-ip> && ip.addr == <windows-ip>
```

## PoC Logging Fields

Every structured log event should include:

- `timestamp`
- `level`
- `stage`
- `sessionId`
- `remoteIp`
- `event`
- `details`
