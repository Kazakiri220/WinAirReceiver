# Fable 5 Responses to Guidance Requests

Authoritative rulings for every question in `docs/fable-guidance-requests/` (01–06). Numbering
mirrors the request files (e.g. **02.3** = file `02`, question 3). These are decisions — implement
them unless a concrete conflict appears, in which case stop and flag (see discipline below).

Read `docs/design/README.md` (house rules) and `docs/design/implementation-guidance.md` (the six
confirmed decisions) first; this file refines them at the edge-case level and does not reopen them.

---

## Dissemination discipline (how Codex propagates these rulings)

This file is the **source of truth** for these rulings, but it should not live forever in parallel
with the phase docs and drift. Codex owns propagating them:

1. **Merge the substance into the relevant phase doc + code**, in that doc's own voice — do not copy
   this file's wording verbatim into `pX-*.md`. Example: ruling 02.1 (nonce delete-on-success) becomes
   a concrete line in `p6-files-and-diagnostics.md §P6.5` and a test, not a quote of this file.
2. **Once every ruling in a request file is merged into a design doc + reflected in code/tests**, mark
   that request file resolved: add `> Resolved <date> — merged into <docs/paths>.` at its top and move
   it to `docs/fable-guidance-requests/resolved/`. **Do not delete** the request files — the Q&A trail
   is audit history.
3. **Precedence when documents disagree:** house rules (`design/README.md`) > this file &
   `implementation-guidance.md` (both mine; safe to merge, prefer the more specific) > phase docs >
   a request file's "proposed" text. Code comments cite the *constraint*, never "because Fable said so."
4. **Do not self-revise a ruling.** If implementation reveals a ruling is wrong or impossible, leave it,
   write a new short request file (`07-...md`) describing the conflict, and mark the affected work
   `needs-fable-review`. Same for 06.* if Wireshark/reference comments disagree with the byte layout.
5. **Provenance / legal wording is not a Fable ruling** (01.4). It is the maintainer's to write; the
   embedding mechanics do not depend on it — implement those and leave a marked placeholder for the
   text. Everything else in this file is actionable now.

---

## 01 — RAOP key embedding

**01.1 Storage form.** Source constant, in Core: `internal static class RaopCompatibilityKey` at
`src/WinAirReceiver.Core/Raop/RaopCompatibilityKey.cs`, holding the base64 string. File-top comment:
"public AirPort Express compatibility key, intentionally committed, not a user secret." Tests assert
**both** (a) byte length + SHA-256 against a pinned expected value (guards accidental edits) **and**
(b) it loads successfully through the existing key loader and can decrypt a known `rsaaeskey` vector
(proves it's a *usable* key, not just the right bytes). Length/hash alone is insufficient.

**01.2 Fallback order.** Confirmed: configured `RaopKeyFile` → else embedded key. A **configured**
external key that fails to load (missing/unreadable/malformed) **blocks startup** with a clear error
naming the failure and telling the user how to recover: "clear the RAOP key file setting to fall back
to the built-in compatibility key." Do not silently fall back — the user asked for that file
explicitly; hiding the failure could leave them unknowingly on the wrong key. Embedded-key load
failure is a build bug → also fail loud.

**01.3 Logging.** `raopKeySource = "external_file" | "bundled_compat"` — yes. `bytes = <length>` —
acceptable (a length is not sensitive). External key **path: omit entirely** by default (paths carry
usernames/dir structure and have low diagnostic value; the user knows what they configured); if a
future need arises, basename-only through the redactor. Never log base64 or hash by default.
Diagnostics summary: yes, include `bundledRaopCompatibilityKey: true|false` — cheap and helps triage
"why does/doesn't it connect."

**01.4 Provenance wording — out of scope for these technical rulings.** The provenance / legal text is
the maintainer's to write; Fable does not rule on it. Implement the embedding mechanics (01.1–01.3,
01.5–01.6) independently; where a README / `NOTICE` / `legal-notes.md` paragraph is needed, leave a
clearly marked placeholder and get the wording from the maintainer. Do not invent or infer legal
wording.

**01.5 Packaging report.** Confirmed: keep the forbidden staged-file tokens; add manifest line
`bundledCompatKey=True`; keep `secretsExcluded=True` meaning *user* secrets/logs/config are excluded
(document that phrase's meaning in `docs/release-packaging.md`). 0.1.1 release notes **should**
explicitly mention the bundled key — transparency is part of the risk posture.

**01.6 Migration.** Confirmed: remove the property, ignore the old JSON field on load (verify
`System.Text.Json` is not configured to throw on unknown members), embedded key takes over when no
`RaopKeyFile` is set. No migration prompt. **Do** increment the settings version (→ 3) to mark the
semantic change for diagnostics/future migrations, even though no active migration step runs.

---

## 02 — P6 security carry-overs

**02.1 Nonce replay.** Delete-on-success is enough for 0.2 — confirmed; no `nc` tracking yet.
**Only successful auth consumes the nonce**; failed attempts must keep it valid until expiry (else an
attacker's wrong responses could burn a legitimate user's nonce — an auth DoS). Binding to remote IP
is an acceptable optional hardening but not required (NAT / multiple client connections make it
imperfect); do not bind to the TCP connection (RTSP legitimately reuses a connection for many
requests).

**02.2 Basic removal.** Confirmed: remove the scheme dispatch entirely; a `Basic` header with the
correct password must not authenticate (add that negative test). No compatibility exception. No new
log event — it falls through to the existing `unsupported_authorization_scheme` failure path (already
a warning-level challenge).

**02.3 Connection cap.** Default **16, not 8** — 8 risks tripping in normal use (iOS opens several
probe/DACP connections plus reconnect churn); socket/handler pressure at 16 is still trivial and this
is DoS protection, not a hard resource limit, so lean generous. On overflow: **immediate TCP close
after a structured warning**, no `503` (constructing an RTSP response means first reading the request
under the very pressure the cap exists to shed; a slowloris client may never send a valid request).
Probe connections count the same as playback — confirmed (the resource is the socket/handler).

**02.4 Global exception handlers.** Install both handlers; wrap fire-and-forget startup to catch +
store + surface. Do **not** auto-export diagnostics on crash (export can itself fail/hang and writes
user data silently) — log/show only, and offer an "Export diagnostics" button in the error UI for the
user to trigger. For pre-logging startup failures, write `fatal-error.txt` to the data folder (fall
back to `%TEMP%\WinAirReceiver-fatal.txt` if the data folder can't be resolved): timestamp + exception
type + message + stack, **run through the redactor** (never leak key/password even in a crash dump).
Yes, `fatal-error.txt` is wanted — it's the only clue for a crash-before-UI.

**02.5 Settings validation.** Receiver name: trim, non-empty, strip control chars, and cap at **63
bytes of UTF-8, not 63 characters** — it becomes a DNS-SD label and the DNS label limit is 63 *bytes*
(audit L7; a Chinese name is 3 bytes/char, so ~21 chars hit the limit). Truncate on a byte boundary
without splitting a multibyte char. Ports below 1024: **allow with a warning**, don't reject (Windows
doesn't require admin for low ports the way Linux does; the default 5000 never triggers this; advanced
users may have a reason). Invalid **loaded** settings: **run on safe defaults + surface the error
prominently** (diagnostics + tray), do not silently repair (hides the problem, may clobber intent) and
do not block startup (corrupt settings shouldn't make the app un-launchable).

**02.6 Version stamping.** Source of truth: **`Directory.Build.props` `<Version>` as the default,
overridable by the publish/package script's `-p:Version=`** (local builds get a sane version, release
builds are pinned). `AssemblyVersion = major.minor.0.0` (stable), `FileVersion` +
`InformationalVersion = full release version` — the .NET convention; keeps assembly identity stable
while human-facing version tracks the release.

---

## 03 — P6 raw PUT upload MVP

**03.1 Body support.** **MVP requires `Content-Length`; defer chunked.** The real raw-PUT clients (iOS
Shortcuts "Get Contents of URL" with a File body) send `Content-Length`; Safari browser uploads are
POST multipart (separate track). Requiring a declared length keeps the MVP small and makes the quota
math exact. Reject no-length-and-not-chunked with **`411 Length Required`**; reject multiple/conflicting
`Content-Length` with `400`. When chunked lands later: prefer a `400` if a response can still be
written, else close; cap the running decoded total.

**03.2 Filename header.** `X-Filename`, value **percent-encoded UTF-8** (HTTP headers are ASCII;
Chinese filenames must survive) — decode, then run through `FileNameSanitizer`. Query-string fallback
`?filename=` allowed; precedence `X-Filename` > query > generated. Generated name:
`upload-<yyyyMMdd-HHmmss>-<4 hex>.bin` (the random suffix avoids same-second collisions; production
code may use the real clock — the `Date.now` ban is workflow-scripts-only). Never derive the extension
from `Content-Type`; keep a sanitized original extension if present, else `.bin`.

**03.3 Error responses.** Confirmed mapping + additions: `413` too large, `507` insufficient storage,
`400` malformed, `503` concurrency/quota full, **`411`** missing length, **`403`** upload disabled,
`409` only as an unreachable collision backstop. User-facing bodies (Shortcuts/Safari show the body —
keep them plain):
- 413: "This file is larger than the receiver's upload limit (<cap>)."
- 507: "Not enough free space on the receiving PC."
- 503: "The receiver is busy with other uploads. Try again in a moment."
- 411: "This upload needs a Content-Length. Use the share shortcut or the upload page."
- 403: "File upload is turned off on this receiver."

**03.4 Quota arithmetic.** Concurrent uploads: **3 (a setting)**. Aggregate in-flight bytes is **not a
separate setting** — it's derived: admission requires `sum(reserved) + thisDeclaredLength ≤ freeSpace −
1 GB margin` **and** `activeCount < 3`. Reserve the declared length up front, release on completion or
failure. Reserve-by-declared is intentionally conservative for early-failing uploads — acceptable,
because the reservation is transient and only bites within the 3-way concurrency window, which is
exactly the disk-exhaustion case it defends.

**03.5 Receive-root validation.** Drop the "must be inside the user profile" rule — a Downloads folder
redirected to `D:\Downloads` is legitimate. Rule instead: **writable, not a system directory
(Windows/System32/Program Files), not a bare drive root, exists or is creatable.** Cloud-sync
detection (best-effort, MVP): compare the resolved root against `%OneDrive%` / `%OneDriveConsumer%` /
`%OneDriveCommercial%` env paths — prefix match → the enable-time notice; undetected → no notice (it's
informational, not a boundary). **Reject UNC / network drives as the receive root in MVP** (permission/
latency/availability problems, odd semantics) — local folders only.

**03.6 Atomic write.** Write to `<root>\.incoming\<guid>.part`, flush to disk, rename to final with a
` (n)` collision suffix. `.incoming` is **hidden**. **On startup, delete all `.part` files** in
`.incoming` (no upload is in flight at startup — they're all residue); no separate age threshold, no
runtime sweeper. Preserve the sanitized original extension on the final file (users need to recognize
the type); `.bin` only when there is none.

**03.7 mDNS.** `_http._tcp.local.`, advertised **only when the web service is enabled**, TXT `path=/`
only. **Do not** put upload/status-enabled flags in TXT — advertising which capabilities are on hands
the LAN a targeting hint for no user benefit. Instance name: `<receiver name> Files` to distinguish it
from the AirPlay service.

---

## 04 — multipart & web status

**04.1 Multipart review gate.** Before it becomes user-facing, provide all three: (a) a short
state-machine description (states + transitions, prose or ASCII — no formal UML), (b) the hostile-body
test table (input → expected), (c) the code diff plus a threat-model checklist covering: boundary
spanning read buffers, per-part header size cap, first-file-only, missing final boundary rejected,
filename through `FileNameSanitizer`, total-bytes cap. Raw PUT stays independently available meanwhile.

**04.2 Multipart scope.** First file part only — confirmed. Browser multiple-select **unsupported in
0.2**: process the first file part, ignore additional non-file fields (bounded), and stop at a second
file part rather than allocating for it; respond noting only the first file was stored. Don't hard-fail
the whole request.

**04.3 Status projection.** running/stopped/faulted: yes. receiver name: yes (already advertised).
**Selected local address: omit** (multi-NIC topology leak, no value — the viewer already reached the
IP). **Sender IP: omit — expose only `senderConnected: true|false`** (the sender is a *third party*;
publishing another device's IP on an unauthenticated page is a privacy overreach). now-playing
title/artist/album/duration/position/hasArtwork, volume/muted: yes (that's the page's purpose, and the
exposure is exactly why the status sub-toggle defaults off). Fault: expose `faulted: true` + a
sanitized short category, never the raw exception text.

**04.4 Artwork.** `GET /api/artwork`, bytes + stored MIME, `404` if none, `ETag` = SHA-256. Cache:
**`Cache-Control: no-cache` + ETag** (revalidate-with-304), **not** `no-store` (no-store forbids
caching and makes the ETag pointless). No privacy copy beyond the status-toggle text.

**04.5 Web page.** Single embedded HTML, inline CSS + vanilla JS, no external assets — confirmed;
minimal functional first pass is acceptable. Required copy: upload area — "Files are saved on this PC
(<receiver name>). Max <cap>."; status footer — "This page shows what's currently playing and is
visible to anyone on your local network." QR code: **deferred out of P6.3** (show the URL as text);
optional later.

**04.6 Switch behavior.** Master off → no listener. Master on + status off + upload on → `/` serves a
**minimal upload-only page** (not 404 — 404 reads as "broken"). Master on + status on + upload off →
status page works; upload routes and `/api/status`-vs-upload return **`403` + plain-language** ("File
upload is turned off on this receiver."). Disabled sub-routes are **`403` explanatory, never `404`**
(403 says "exists but off," which is truthful and doesn't send the user debugging a phantom outage).

---

## 05 — P7 native Windows smoke

**05.1 TFM bump verification.** Change only the Windows csproj; verify build, single-file publish via
existing scripts, and Core still `net10.0`. Additional checks: the package script's managed-DLL
single-file assertion still passes, and **`p5w1` stays zero-warning** (a TFM bump can surface new
analyzer warnings, which are build failures here). Release notes: **yes, mention the Windows 10 2004
minimum** briefly.

**05.2 Toast registration.** Detect portable mode by an **explicit signal**, not path magic: a
`--portable` flag or `--config-dir` pointing beside the exe → portable → don't write a Start-Menu
shortcut. Default (%APPDATA% data folder) → normal → may register. Registration failure: **log-only +
an info finding in diagnostics**, never a popup. Provide a tray **"Enable notifications"** item so
portable/failed users can opt in (it attempts the shortcut registration on click).

**05.3 Toast events.** MVP events: **receiver fault** and **unexpected sender disconnect** (only if the
connection lasted > ~10 s, to skip probe noise). **Connect: no toast by default** (the user just acted;
low value) — opt-in. Debounce same kind within 30 s. Notification preferences setting: fault on,
disconnect on (with threshold), connect off.

**05.4 SMTC smoke pass.** Minimum: overlay shows title/artist during playback; hardware play/pause maps
to DACP and changes iPhone playback; next/previous map; stop/disconnect clears or marks stopped.
**Artwork optional for the MVP pass** (show if present; absence isn't a failure). Media-key arbitration:
**documented expected behavior, not a failure** — verify keys act on WinAirReceiver when it is the
most-recently-active media session; don't require it to preempt other media apps.

**05.5 Now Playing / GDI.** UI-state aggregator marshals to the UI thread; decode artwork off-thread;
dispose the previous `Image` every update. GDI smoke: **rapid track-change ×50 while watching the
process GDI-object count not grow monotonically** — a **script checklist**, not a production metric
(optionally show the process GDI/handle count in the diagnostics window as a dev aid, but acceptance is
the checklist).

**05.6 Dark mode.** **Not required for the P7.1 MVP** — ship tray states + Now Playing window first.
If added: `Application.SetColorMode` preferred with the experimental warning suppressed *locally*; if
it's unstable on the target .NET 10 build, fall back to `DwmSetWindowAttribute` dark title bar + basic
manual back/fore colors (don't chase pixel-perfect theming), and never let it block release.

---

## 06 — P8 sender timing

**06.1 Layout review artifacts.** Reference captures: **shairport-sync acting as sender** into our
receiver, Wireshark on the control/timing channels (open-source, reproducible) — plus, if hardware is
available, a genuine iTunes→AirPort Express capture. **Yes: Fable 5 reviews the hand-written byte
vectors + capture comparison after self-target passes and before touching shairport/hardware** — the
highest-cost place for a timing error to hide.

**06.2 NTP clock.** Production source: **`Stopwatch` (monotonic) anchored to one `UtcNow`→NTP reading
at start** — pure `UtcNow` jumps on NTP re-sync / user clock changes (which would wreck audio timing);
pure `Stopwatch` has no absolute time. Anchor once, advance by the monotonic delta. RTP timestamp
advances by sample count, independently. Timestamp-math tests use an injected fake clock with **exact**
byte assertions (deterministic); drift lives in loopback/long-run, not unit tests.

**06.3 Initial latency.** Parse `Audio-Latency` from the RECORD response; pre-buffer ≥ it. Fallback
when absent: **11025 samples (0.25 s @ 44.1 k, the classic AirPort value)** with a warning. Self-target
test **does** assert the receiver's `6174` is parsed and used (validates the parse→use chain).
shairport/hardware with no header: **don't fail — use the fallback + warning** (interop over strictness;
the warning aids audio-quality triage).

**06.4 Sync cadence.** 1 Hz for self-target MVP — confirmed. Change trigger: if the receiver's buffer
occupancy drifts monotonically or an underrun occurs, raise cadence (2–3 Hz); stable → stay 1 Hz. Drive
sync from an **independent timer**, not the audio-send loop (sync is periodic clock alignment; coupling
it means a stalled audio loop also stalls sync, compounding the problem).

**06.5 Retransmit.** Omit for self-target and any wired/loopback target. **A packet ring buffer becomes
mandatory once the target is over Wi-Fi or physical hardware (P8.3)** — that's the trigger. For
shairport-sync over real Wi-Fi you will need it; shairport on the same host / wired you can defer. Log
received `0x55` requests meanwhile.

**06.6 Loopback round-trip acceptance.** **Exact byte-equal PCM** — uncompressed ALAC escape frames are
a lossless wrapping of PCM, so the decoded output must equal the input bit-for-bit (inequality = a
wrap/unwrap bug). Minimum: **≥ 2 s of audio (~250 packets of 352 samples @ 44.1 k)** to cross at least
one sync interval with many packets. Assert receiver-side: zero underruns, zero decode errors, buffer
occupancy not exhausted, and byte-equal decoded PCM.

**06.7 Hardware ladder.** "Stable buffer occupancy" = over 30 min, the moving average of receiver
buffer occupancy shows **no monotonic trend** (persistent rise = sender too fast, fall = too slow),
stays within a bounded band (≈ ±20 % of the target-latency sample count), with **zero underruns and
zero resync log lines**. Hardware: **any RAOP speaker is acceptable** (AirPort Express is the ideal
baseline but not required; shairport-sync on a Pi counts as a hardware-proxy). Archive as release
evidence: (a) the 30-min receiver JSONL (buffer/underrun metrics), (b) a representative Wireshark
capture, (c) target device/model + result summary — under a release-evidence path.
