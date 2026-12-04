# Implementation Guidance — Fable 5 rulings for Codex

> Status note (2026-07-23): the P6/P7 work ordered below is implemented, and the P8 foundation is
> present with external qualification paused. The old execution-order paragraph is audit history,
> not the current queue. Start from `IMPLEMENTATION_CONTROL.md`; P9 W1–W5 is now active. The
> technical HTTP/upload/WinRT/sender rulings in this document remain binding where applicable.

Authoritative answers to the five questions Codex raised before implementing P6–P8, plus the
agreed execution order. Where a ruling refines a phase doc, the section is cited. These are
**decisions**, not options — deviate only with a concrete reason. Items marked **[MAINTAINER]**
need the repo owner's sign-off, not mine.

Execution order (confirmed): **P6.5 security carry-overs → P6.1 raw `PUT` upload MVP**, before any
web/status/multipart. Rationale: P6.5 builds the reusable safety primitives (connection cap pattern,
wide per-message catch, global exception handlers) and is low-risk with existing audit backing;
P6.1 raw-PUT then proves the new HTTP server + security tests + Windows storage policy on the
smallest possible surface. Multipart and the web page come after that skeleton is trusted.

## Confirmed decisions (maintainer signed off, 2026-07)

All six open decisions are settled. One-line summaries; details in the cited sections.

1. **Hand-rolled HTTP, not `HttpListener`** (§1). `HttpListener` needs a `netsh http add urlacl`
   admin step to bind a LAN-reachable prefix — that directly contradicts P6.2's zero-friction goal.
   Reuse the hardened `RtspMessageReader` shape.
2. **Default receive folder `Downloads\WinAirReceiver`** (§1), resolved via the Downloads
   known-folder API (`FOLDERID_Downloads`) — never string-built from `%USERPROFILE%`, since Downloads
   is often redirected. Warn (don't block) at enable time if it sits under a cloud-sync root.
3. **Accept the TFM bump** to `net10.0-windows10.0.19041.0`, **host project only — never `Core`** (§3).
4. **RAOP key embedding confirmed and prioritized** — pulled ahead as a 0.1.1 fast-follow (see
   roadmap); it needs none of the new HTTP framework. Only the provenance *wording* still belongs to
   the maintainer (§2).
5. **Per-file upload cap 4 GB** default, backed by free-space precheck + aggregate in-flight quota;
   rejects must be plain-language (§1).
6. **P8 MVP = system-mix loopback only**; per-app deferred, but `IPcmAudioSource` is shaped as a
   generic audio source so per-app is later an added implementation, not a refactor (p8 §P8.1).

---

## 1. HTTP upload security (refines p6-files-and-diagnostics.md §P6.1)

### Transport: hand-rolled HTTP/1.1 (confirmed)

`HttpListener` (http.sys) needs `netsh http add urlacl` — an **admin** step — to bind any
LAN-reachable prefix (`+:port` / `<ip>:port`); only `localhost` is free. Requiring an elevated netsh
step to receive a file would contradict the entire zero-friction premise of P6.2. Hand-roll on
`TcpListener`, reusing the already-hardened `RtspMessageReader` (RTSP is "HTTP-shaped with a
different request line" — the bounded-buffer + read-timeout + connection-cap discipline is already
written). http.sys's only real edge is TLS termination, and MVP ships plain HTTP anyway.

### Default receive folder (confirmed)

`Downloads\WinAirReceiver`, **resolved via the Downloads known-folder API (`FOLDERID_Downloads` /
`SHGetKnownFolderPath`)** — do not string-build `%USERPROFILE%\Downloads`; Downloads is frequently
redirected to another drive or OneDrive and the literal path would be wrong. Do not force a first-run
picker (setting overrides). At enable time, if the resolved root sits under a cloud-sync folder
(OneDrive), show a one-line notice ("received files will sync to your OneDrive") — inform, don't block.

### Size limits — a single cap is not enough

Three independent bounds, all required:

- **Per-file cap:** default **4 GB** (covers essentially all iPhone photo/video incl. long 4K),
  configurable, with a **hard code ceiling of 64 GB** so a bad setting can't become absurd. iPhone
  ProRes can exceed this — that's fine, it's an edge the user can raise the setting for.
- **Free-space precheck:** before accepting a `Content-Length` upload, require target-drive free
  space `> declaredLength + 1 GB` margin, else respond `507 Insufficient Storage`. For chunked (no
  declared length), check free space *while streaming* and abort below the margin. A per-file cap
  alone does not stop disk exhaustion — an attacker sends many just-under-cap uploads.
- **Aggregate in-flight quota:** cap concurrent uploads (default **3**) **and** total in-flight
  bytes across all connections. Multiple concurrent uploads each under the per-file cap still add
  up; the aggregate byte quota is the real disk-exhaustion guard and is the bound most likely to be
  forgotten.

### chunked / multipart boundaries

- **chunked:** cap the running decoded total (→ per-file cap); also bound the chunk-size line length
  and ignore-but-bound chunk extensions. Abort the connection on any overflow.
- **multipart:** the highest-risk parser — **defer it out of the MVP** (matches the agreed order).
  When built: streaming boundary state machine (never buffer the whole body to find the boundary,
  boundaries cross read buffers); per-part header size cap; take only the first/`name="file"` part
  and ignore the rest (no multi-file amplification); missing final boundary → reject as incomplete;
  the part's `Content-Disposition` filename goes through `FileNameSanitizer` like everything else.
  It's pure and offline-testable — build it with a hostile-body test table and flag it for a Fable 5
  review pass before it ships.

### Directory confinement — three layers (all three, in order)

1. basename-only (strip everything up to the last `/` or `\`);
2. `FileNameSanitizer` (traversal / reserved names / illegal chars / trailing dot-space / length);
3. build destination, `Path.GetFullPath`, assert `StartsWith(root + separatorChar)`
   case-insensitively. The `.incoming` staging dir lives **inside** `root` too.

Additional: validate the receive root at *enable* time (inside the user profile, writable, not a
system dir); surface failure via P6.2 self-diagnosis. Optional hardening to note but not block MVP:
resolve the real path before writing (junction/symlink defense) and warn if root sits under a
cloud-sync folder (OneDrive) since that silently re-uploads received files off-machine.

### Two switches, not one — **ruling: split them**

Master setting **"Enable local web service" (off by default)** — when off, the HTTP server does not
listen at all (no port bound, zero attack surface). Under it, two independent sub-toggles:
**"File upload"** (an unauthenticated LAN *write* capability) and **"Status page"** (a *privacy*
exposure of now-playing/artwork). Different risks, different consent; near-zero cost to separate
(each gated at routing). Someone may want a read-only dashboard without exposing write, or vice
versa.

---

## 2. RAOP key embedding — landing text & package hygiene (refines §P6.5)

**Confirmed and prioritized:** embedding is decided, and it is pulled ahead of the rest of P6 as a
**0.1.1 fast-follow** (see roadmap) because it depends on none of the new HTTP framework and is the
single biggest usability win. The only piece still owned by the maintainer is the *wording* of the
provenance text below.

### It does NOT conflict with the package forbidden-token gate

`package-release.ps1:132` scans **staged file names** in the release zip for `raop-key.b64` etc. The
embedded key is compiled into the exe as an **embedded resource / source constant** — it never
appears as a standalone file in the stage dir, so the gate does not fire. Do **not** ship the key as
a loose `.b64` file in the package. Concretely:

- Embed as a base64 **string constant in source** or an `<EmbeddedResource>` named *without* the
  token `raop-key.b64` (e.g. `AirPortExpressCompatKey`). This keeps the gate clean and makes the
  semantics explicit: *public compatibility key, not a user secret.*
- This resource file **is intentionally committed** (it's product now), which is the opposite role
  from the gitignored dev key at `.secrets/raop-key.b64`. Same key bytes, two roles — don't confuse
  them, and leave the `.gitignore` `.secrets/` rule untouched.
- Remove `DevelopmentRaopKeyAutoDetect` (audit L5); keep the external key-file **override** for users
  who want their own. Developers no longer need a local `.secrets` key — the built-in one works.
- Redaction unchanged: never log the bytes, embedded or not.
- Add a manifest line `bundledCompatKey=True` and keep `secretsExcluded=True` meaning *user* secrets
  (password / private config / logs) — the public compat key is not a "secret" in that sense.

### Provenance text — out of scope (maintainer owns it)

The README / `NOTICE` / `docs/legal-notes.md` provenance wording is the maintainer's to write; it is
not a Fable ruling and nothing here should invent or infer it. The embedding mechanics below do not
depend on it — implement them and leave a marked placeholder for the text.

---

## 3. WinRT route (refines p7-native-windows.md §P7.2) — CONFIRMED

- **TFM bump accepted** to `net10.0-windows10.0.19041.0` (path A): the projections are Windows SDK,
  not NuGet; single-file publish is unaffected (verify against `scripts\p1w4-publish-windows.ps1`).
  **Bump the `WinAirReceiver.Windows` host project only — never `Core`**, which must keep its
  host-agnostic `net10.0` shape (house rule 4). In 2026 the 19041 floor excludes essentially no one
  (Win10 ≤1909 is EOL; the project already references the WinForms SDK, so this is not a new class of
  dependency).
- **Minimum build 19041** (Windows 10 2004 / 20H1). Rationale: 1909 and earlier are EOL; 2004+ is
  near-universal; and P8's per-app process-loopback also needs 2004+, so this floor serves P8 too.
- **Toast AUMID / Start-Menu shortcut — minimal correct implementation:**
  1. `SetCurrentProcessExplicitAppUserModelID("WinAirReceiver")` at process start (stable AUMID);
  2. **first-run only**, create a Start-Menu shortcut carrying `PKEY_AppUserModel_ID` = that AUMID
     (`IShellLink` + `IPropertyStore` COM, hand-rolled — **not** CommunityToolkit, which is NuGet).
     Windows needs this shortcut to associate the AUMID with a displayable app identity, or toasts
     silently don't show. Skip if it already exists (idempotent);
  3. send toasts under the same AUMID.
  - **Portable-mode reconciliation:** a portable/green build shouldn't write to the Start Menu. Ruling:
    toasts **degrade gracefully to off** when the shortcut isn't/can't be created — no error, no toast.
    Portable/headless doesn't chase toasts anyway. This resolves the portability-vs-toast tension.
  - Actionable toasts (click callback) need a COM activator + CLSID registration — **MVP ships
    non-actionable**; document the upgrade path only.

---

## 4. RAOP timing/sync details (refines p8-airplay-sender.md §P8.2)

RAOP (AirTunes v2) uses the three UDP channels negotiated in SETUP. **Cross-verify exact byte
offsets with Wireshark + shairport-sync source *comments* before trusting the layout below** — per
`docs/decisions.md` reading comments and Wireshark comparison is allowed, copying code is not. The
structure (consistent across shairport-sync / pyatv / owntone):

**Channels & payload types** (7-bit PT in RTP header byte 1; marker bit = high bit):

| Channel | Packet | PT | Direction |
| --- | --- | --- | --- |
| control | sync | 84 (0x54; 0xD4 w/ marker) | sender → receiver |
| control | retransmit request | 85 (0x55) | receiver → sender |
| control | retransmit reply | 86 (0x56) | sender → receiver |
| timing | request | 82 (0x52) | receiver → sender |
| timing | response | 83 (0x53) | sender → receiver |
| data | audio | 96 | sender → receiver |

**Sync packet (control, 20 bytes):** `80` | `D4`(first/immediate, marker) or `54`(subsequent) |
`00 07` | **RTPtime "now − latency"** (u32 BE, the sample that should be playing *now*) | **NTP now**
(u64: 32-bit seconds since 1900 + 32-bit fraction) | **RTPtime "now"** (u32 BE). First sync sets the
marker; then periodic.

**Timing response (timing, 32 bytes)** — the one you must generate; `80` | `D3` | `00 07` | `0000_0000`
| **origin ts** = echo of the request's transmit timestamp | **receive ts** (NTP, when you received
the request) | **transmit ts** (NTP, when you send this). The receiver runs the standard NTP
offset/delay calc from its T1(request-send)/T2(=your receive)/T3(=your transmit)/T4(response-recv).

**Key simplification for the sender:** the **timing channel is receiver-driven** — the receiver sends
`0x52` requests (~every 3 s); the sender only has to *respond* with `0x53`. No sender-initiated
timing loop. This meaningfully lowers P8 complexity.

**NTP ↔ RTP:** RTP timestamp counts samples (44100 Hz, +352 per packet). The timing channel maps
NTP↔local clock; sync packets map RTPtimestamp↔NTP. Together the receiver places each sample at an
absolute play instant. NTP epoch is 1900; fraction is /2³².

**Initial latency:** take it from the **target's RECORD response `Audio-Latency` header**, do not
hard-code. Our receiver returns `6174`; classic AirPort Express uses ~11025 (or ~2 s buffering on
hardware). Pre-buffer ≥ latency; feed the "now − latency" field of the sync packet from it.

**Sync cadence:** start at **1 Hz** (first sync immediate/marker), tune against the receiver's P7.5
buffer-occupancy metric — increase only if drift appears.

**Retransmit (0x55/0x56):** **not in the MVP.** Loopback/self-target doesn't lose packets; log
received `0x55` requests but don't service them. Add a sender-side ring buffer of recent audio
packets to service retransmits in P8.3 (Wi-Fi / hardware), where loss is real.

**Hardware interop debugging ladder:** self-target (receiver JSONL as oracle) → shairport-sync
(`-v` verbose logs, watch for "resync") → hardware, with Wireshark capture of a genuine
iTunes→AirPort session as ground-truth byte comparison. Drift pass = ≥30 min with stable buffer
occupancy, zero underruns, no receiver resync.

---

## 5. Acceptance criteria per sub-item

Principle: pure logic / parsing / DSP / protocol encoding **must** be green in automated tests
(unit or loopback integration); COM/UI/OS integration gets automated coverage of the *logic behind
the seam* (fakes) **plus** a manual smoke checklist under `scripts/`; cross-device interop, long-run
drift, real media keys, and real toasts **require hardware**.

| Sub-item | Done = | Verification |
| --- | --- | --- |
| P6.5 carry-overs | nonce-replay rejected; Basic path gone; conn-cap honored; global handlers installed; version stamped | automated (unit + release-verify) |
| P6.1 raw PUT | byte-equal file on disk; oversize→413; free-space→507; traversal name confined; conn/quota caps honored | automated (loopback integration) |
| P6.1 multipart | hostile-body table passes; first-part-only; incomplete rejected | automated (unit) + **Fable 5 review** |
| P6.2 self-diagnosis | verdict logic correct over fake probes; firewall add idempotent | automated (verdict) + manual smoke (COM/elevation) |
| P6.3 web/status | endpoints correct; status JSON never leaks secrets (fed-secret redaction test) | automated (API) + manual (browser/iPhone) |
| P7.1 tray/window | UI state-machine transitions correct; no cross-thread/GDI leak in smoke | automated (state machine) + manual |
| P7.3/7.4 toast/SMTC | button→DACP & nowplaying→display mappings correct; debounce logic correct | automated (mappings/debounce) + **hardware smoke** (real media keys, overlay, toast) |
| P8.1 capture | resample 48→44.1 within tolerance, no clip, silence-fill continuous | automated (DSP) + manual capture |
| P8.2 sender MVP | loopback round-trip: receiver decodes sender's known PCM; timing math correct vs fake clock | automated (loopback + timing math) |
| P8.3 hardware | ≥30 min clean on shairport-sync then hardware | **hardware, long-run** |
| P8.4 MQTT | wire-format encoding (incl. remaining-length varint) correct; publishes to fake broker | automated (unit + fake broker) |

Anything in the "hardware" rows cannot be signed off by CI alone — gate those on a manual pass and
say so in the PR.
