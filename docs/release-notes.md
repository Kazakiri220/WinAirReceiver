# Release Notes

## P9 file exchange development status — not release-qualified

P9-W1 through P9-W4 now have an automated implementation slice for temporary, bidirectional file
exchange on a trusted private LAN. The verified automated surface includes Windows-selected files
served through bounded full/single-range/HEAD streaming, safe opaque-id routing and attachment
headers, a four-download lease cap, file mutation/deletion detection, stop/replace/expiry
semantics, rate-limited join-code redemption, and a temporary multipart upload page. The temporary
upload gate remains separate from the persistent raw `PUT /upload` Shortcut gate.

Canceled raw and browser uploads now remove incomplete staging files immediately, instead of
waiting for startup cleanup. Upload slots and byte reservations are released so transfers can be
retried without restarting the receiver.

The 2026-09-06 iPhone 15 Pro Max report was traced to a successfully stored upload that was hard
to locate. The tray now has one direct **File exchange...** entry, and the window separates
connection, files to send, and received files. It shows the latest receipt and actual receive
folder with Open/Change actions, and requests a desktop notification after successful storage.
The phone confirmation also points to the PC's receive folder. Join codes default to six digits
and can be customized to 4–12 case-insensitive ASCII letters/digits. Deliberately reusing a custom
code admits the new session; old direct URLs still expire. Persistent Shortcut upload settings
are grouped under **Settings → Local web (advanced)**.

The P9 smoke preflight covers Core tests, solution build, single-file publish checks, Windows smoke,
and a secret/path scan. This is automated evidence only. iPhone Safari, iPhone Shortcut enable/
disable behavior, a second Windows PC, real-LAN lifecycle/network recovery, long-duration/resource
stability, and simultaneous AirPlay playback during transfers still need qualification evidence.
P9 must not be described as release-qualified until those required gates are completed.

The current `0.3.0` release conclusion is unchanged. The P8 external-target sender remains an
experimental, pending qualification path; shairport-sync or hardware interoperability, packet
capture comparison, and long-run drift evidence are still deferred.

## 0.3.0 — 2026-07-14

- Windows host now targets Windows 10 2004 / build 19041 or newer and uses Windows SDK WinRT projections for toast and SMTC integration without adding NuGet dependencies.
- Tray UI now has a four-state receiver model and generated state icons for stopped, waiting, playing, and faulted states.
- Added a Now Playing window with artwork, title/artist/album, progress, volume, and DACP transport controls.
- Added the host-side WinRT media/toast bridge: a hidden HWND obtains SMTC for Now Playing metadata, timeline, artwork, and media-key-to-DACP mapping; registered normal-mode installations can show native fault/disconnect toasts. Portable or unavailable Windows integration degrades to diagnostics logging without affecting audio.
- Added live packet-loss, jitter, buffer-occupancy, decode-error, and underrun metrics to Diagnostics.
- Added dedicated redacted `smtc` and `toast` events so diagnostics can distinguish physical media keys from tray/window DACP controls and confirm Windows projection/notification submission without logging song text.
- Real iPhone/Windows smoke submitted 120 SMTC projections, mapped 19 physical media-key actions to 19 successful DACP HTTP 200 responses, submitted the expected disconnect toast, and produced zero warning/error events. Rapid artwork changes left the GDI count stable after the pass.
- Added MQTT 3.1.1 QoS 0 event publishing as an optional best-effort integration.
- Includes an experimental system-audio RAOP sender preview with self-target, encryption, timing, and retransmit automated coverage. External shairport-sync/hardware interoperability, representative packet capture, and 30-minute drift qualification remain deferred and are not claimed for 0.3.0.

## 0.2.0

- Digest authentication nonces are now single-use after successful authentication; failed attempts no longer burn the nonce.
- RTSP Basic authentication was removed entirely, including the correct-password Basic path.
- RTSP now enforces a 16-client concurrent connection cap and closes overflow connections immediately after a structured warning.
- Windows host fatal errors are written to a redacted `fatal-error.txt`; diagnostics export remains user-triggered.
- Loaded settings now validate receiver names and RTSP ports at the settings boundary, surfacing warnings while preserving invalid settings files.
- Assemblies and published executables now carry explicit version metadata from `Directory.Build.props` or the package/publish version override.
- Added the raw `PUT /upload` LAN file-receive MVP behind an off-by-default local web-service switch.
- File upload uses `Content-Length` only for this MVP, with a 4 GB default per-file cap, 64 GB hard ceiling, 1 GB free-space margin, and a 3-upload concurrency cap.
- Received files are written through a hidden `.incoming` staging folder, flushed, then renamed into the receive folder with collision suffixes.
- The local web service advertises `_http._tcp.local.` with `path=/` only when enabled; multipart/browser upload remains deferred.
- Discovery diagnostics now report firewall, network profile, advertised-interface, sender-subnet, mDNS, and RTSP listener findings, and diagnostics exports include `discovery-diagnosis.json`.
- The diagnostics window includes a firewall repair action that launches only the repair command elevated and creates an idempotent program-scoped Private-network Windows Firewall rule.
- Added the local web status page and `/api/status` / `/api/artwork` endpoints behind a separate off-by-default status-page switch; the status API omits sender IP, selected local address, and raw fault text.
- Browser page uploads now use streaming `multipart/form-data` POST and store only the first file part; raw `PUT /upload` with `X-Filename` remains available for Shortcuts. No-JS form upload remains deferred.
- Added headless/portable operation notes for `--config-dir`, logon startup, Session 0 service limits, DPAPI password portability, and path-specific firewall rules.

## 0.1.1 Fast-Follow

- Built-in RAOP compatibility key is now used by default, removing the first-run local key-file requirement.
- External RAOP key files remain supported as an explicit override.
- Development `.secrets\raop-key.b64` auto-detect was removed.
- Diagnostics report only the RAOP key source (`external_file` or `bundled_compat`), byte count, and whether the bundled compatibility key is active.
- RAOP key provenance/legal wording is intentionally left as a maintainer-owned placeholder in `docs/legal-notes.md`.

## 0.1.0 Initial Release

This release is a Windows AirPlay 1 / RAOP audio receiver focused on local-network iPhone/iPad audio playback.

Validated release path:

- `win-x64` self-contained single-file `WinAirReceiver.Windows.exe`.
- Automated release verification with Core smoke tests, solution build, publish, published-exe smoke, diagnostics zip checks, release file-shape checks, and `git diff --check`.
- Fresh-machine-style smoke from an isolated `%TEMP%` stage without repository-local `.secrets`.
- Published-exe iPhone playback regression on the default IPv4 path.

Latest P5 validation evidence:

- P5-W1 release verification: PASS.
- P5-W2 fresh-machine-style smoke: PASS, with `raopKeyConfigured=False` and `requireNoRaopKeySatisfied=True`.
- P5-W3 published-exe iPhone playback regression: PASS.

## Included

- Windows tray receiver host.
- AirPlay 1 / RAOP audio discovery, handshake, RTP reception, AES decrypt, ALAC decode, and WASAPI playback.
- Receiver name and output device settings.
- Follow-default-output-device behavior.
- Now Playing metadata, artwork, progress, volume, and mute handling.
- DACP remote control commands when a compatible sender advertises DACP.
- Optional AirPlay password.
- Settings migration/reset with DPAPI-protected AirPlay password storage.
- Diagnostics view and diagnostics zip export with redacted settings/logs.
- Runtime JSONL logs are retained for 5 days by default.
- Multi-IPv4 advertisement and session-local address handling.
- Conservative tray-host network-change recovery.

## Known Issues And Boundaries

- AirPlay 2 is not supported.
- Video, screen mirroring, DRM playback, web receiver mode, cloud relay, NAT traversal, and remote accounts are not supported.
- Default discovery/playback is IPv4. IPv6 support is groundwork only and remains explicit opt-in until real iOS IPv6 validation is completed.
- The current test environment cannot validate iPhone IPv6 playback because the active WLAN adapter has no link-local IPv6 address; only virtual adapters have IPv6.
- External RAOP key override files must be valid when configured; clear the override setting to return to the built-in compatibility key.
- One active sender is supported at a time. A new playback session replaces the previous active session.
- DACP remote controls depend on the sender advertising a matching `_dacp._tcp.local.` service while the AirPlay route is active.
- Windows Firewall, router multicast filtering, or blocked UDP 5353 can prevent discovery.
- Wi-Fi/network transitions can still interrupt active playback. The receiver avoids unnecessary restarts during recent RTP activity and restarts discovery/listeners after network changes, but iOS owns the AirPlay 1 RTSP/RTP sender session and may need to reconnect after a real network break.
- Physical output-device unplug/replug recovery has supporting code, but exhaustive hardware stress testing remains a release-validation risk.
- The outbound system-audio sender is an experimental preview. External RAOP receivers are not release-qualified until shairport-sync/hardware, capture comparison, and long-run drift validation complete.
- Portable mode intentionally disables native toast registration. Windows may route physical media keys to another app when WinAirReceiver is not the most-recently-active SMTC session.

## Useful Commands

Release verification:

```cmd
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

Fresh-machine-style smoke:

```cmd
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

Published-exe iPhone playback regression prepare:

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -NoRestore -PrepareOnly
```
