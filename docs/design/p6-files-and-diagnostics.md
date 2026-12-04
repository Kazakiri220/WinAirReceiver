# P6 — Files & First-Run Reliability (0.2)

> Historical implementation note (2026-07-23): P6 is complete. Its hand-written HTTP server, raw
> `PUT`, browser multipart parser, receive-folder handler, local status page, and `_http._tcp`
> advertisement are the supported receive foundation. The current priority is
> [P9 — Bidirectional LAN File Exchange](p9-bidirectional-file-exchange.md), which reuses this path
> for phone/browser → PC and adds temporary, explicitly selected PC → device downloads. Do not
> reimplement P6 or turn its permanent `/upload` toggle on implicitly while building P9.

Goal of the milestone: first remove the RAOP-key first-run barrier, then ship LAN file receive (the
confirmed real need), make discovery failures self-service instead of a support burden, and land the
already-approved 0.1.0 security follow-ups.

Implement in this order (each is independently shippable):

1. [P6.5 RAOP key embedding](#p65-carried-security-items) — 0.1.1 fast-follow; no dependency on the
   new HTTP framework.
2. [P6.5 remaining security carry-overs](#p65-carried-security-items) — nonce replay, Basic removal,
   connection caps, exception handling, settings validation, version stamping.
3. [P6.1 LAN file receive](#p61-lan-file-receive) — raw `PUT` upload MVP first.
4. [P6.2 Discovery self-diagnosis + one-click firewall repair](#p62-discovery-self-diagnosis).
5. [P6.3 Local web status page](#p63-local-web-status-page) — rides P6.1's HTTP server.
6. [P6.4 Headless / portable documentation](#p64-headless--portable-docs).

Read `docs/design/README.md` (house rules) first. `implementation-guidance.md` and
`fable-responses.md` refine the edge cases in this document.

---

## P6.1 LAN file receive

### What / why

Expose a minimal HTTP endpoint on the LAN so an iPhone can push a file to the PC without AirDrop:
Safari upload form for browsers, and — the killer UX — an iOS **Shortcut** that puts a file in the
share sheet and PUTs it to the PC.

### Where it lives

- **Core** — the HTTP/1.1 server primitives and the upload-handling contract, transport-only, no
  filesystem policy:
  - `src/WinAirReceiver.Core/Http/HttpMessageReader.cs` — request line + headers + body, modeled on
    `Rtsp/RtspMessageReader.cs` (reuse its bounded-buffer + timeout discipline verbatim).
  - `src/WinAirReceiver.Core/Http/HttpRequest.cs`, `HttpResponse.cs`, `HttpParseException.cs`.
  - `src/WinAirReceiver.Core/Http/HttpServer.cs` — accept loop, connection cap, per-connection wide
    catch (mirror `RtspServer`).
  - `src/WinAirReceiver.Core/Http/MultipartFormReader.cs` — streaming `multipart/form-data` parser.
  - `src/WinAirReceiver.Core/Http/IUploadHandler.cs` — the seam (host decides destination).
  - `src/WinAirReceiver.Core/Http/FileNameSanitizer.cs` — pure, heavily tested.
- **Windows** — policy + storage:
  - `src/WinAirReceiver.Windows/FileReceive/ReceiveFolderUploadHandler.cs` — writes into the
    configured receive folder (default `Downloads\WinAirReceiver`, resolved via the `FOLDERID_Downloads`
    known-folder API — **not** string-built from `%USERPROFILE%`; see implementation-guidance.md §1),
    streams to a temp file, atomic rename on success.
  - Settings + tray menu entry to enable/disable and pick the folder.

### Transport decision: hand-roll HTTP/1.1 (recommended) vs `HttpListener`

Recommendation: **hand-roll on `TcpListener`**, reusing the RTSP layer's shape.

- `HttpListener` (http.sys) is robust but binding a non-loopback prefix without admin requires a
  `netsh http add urlacl` reservation — that is exactly the permission friction P6.2 is trying to
  eliminate, and it fights single-file portability. It also duplicates a socket/lifecycle/logging
  stack we already own.
- Hand-rolling is consistent with the codebase, needs no admin/urlacl for arbitrary ports, and
  `RtspMessageReader` is 90% of the request reader already. The cost is implementing a *minimal*
  HTTP surface — acceptable because the surface is tiny (see below) and we just built the analogous
  RTSP reader with the right security posture.

Keep the HTTP surface deliberately small:

| Method | Path | Purpose |
| --- | --- | --- |
| `GET` | `/` | Upload page + status (P6.3). |
| `GET` | `/api/status` | JSON receiver/now-playing snapshot (P6.3, redacted). |
| `GET` | `/api/artwork` | Current artwork bytes + content-type (P6.3). |
| `PUT` | `/upload` | **Primary MVP upload:** raw body with `Content-Length`; filename via header/query. |
| `POST` | `/upload` | Browser `multipart/form-data`; streams only the first file part through `MultipartFormReader`. |

Both upload forms require `Content-Length`; reject missing length with `411 Length Required`,
conflicting lengths with `400`, and unsupported transfer encodings with `400`. Raw `PUT` keeps the
filename header/query contract. Browser `POST` accepts only `multipart/form-data`, streams and stores
the first file part, and reports when later file parts were ignored. Chunked transfer encoding remains
deferred. Reject every other method/path with `404`/`405`, except disabled-but-known routes, which
return explanatory `403`.

### Contracts

```csharp
// Core seam. Host decides where bytes go; Core never touches the filesystem.
public interface IUploadHandler
{
    // Called after headers are validated and size cap is known-acceptable.
    // Implementation streams from 'content' to its destination, enforcing its own
    // final placement + atomic rename. 'declaredLength' is -1 for chunked.
    Task<UploadOutcome> HandleUploadAsync(
        UploadRequest request, Stream content, CancellationToken cancellationToken);
}

public sealed record UploadRequest(
    string SuggestedFileName,   // already sanitized by FileNameSanitizer
    string? ContentType,
    long DeclaredLength,        // Content-Length in the MVP; -1 only for a later chunked path.
    string? RemoteIp);

public sealed record UploadOutcome(bool Accepted, string? StoredAsFileName, string? RejectReason, long BytesWritten);
```

`HttpServer` owns: accept loop, connection cap, read/idle timeout, method/path routing, size-cap
enforcement *while streaming*, and calling `IUploadHandler`. It hands the handler a bounded stream
so the handler cannot be tricked into reading past the cap.

### Security notes (this is an unauthenticated write primitive — treat it as hostile)

- **Streaming, never buffer.** Enforce a per-file cap of 4 GB by default, configurable up to a hard
  ceiling of 64 GB. Buffering the body reintroduces audit H2. For the raw PUT MVP, require
  `Content-Length` and reject over-cap uploads before accepting the body.
- **Disk exhaustion guard.** Before a known-length upload is admitted, require target-drive free
  space greater than the declared length plus a 1 GB margin; otherwise return `507 Insufficient
  Storage`. Concurrent uploads are limited to 3 by default. Aggregate in-flight bytes are not a
  separate user setting: admission succeeds only when current reservations plus the new declared
  length fit within available free space minus the 1 GB margin.
- **Filename is hostile.** `FileNameSanitizer` must: take basename only (strip everything up to the
  last `/` or `\`), reject/replace `..`, strip control chars and the Windows-illegal set
  `<>:"/\|?*`, reject trailing dots/spaces, reject reserved device names (`CON PRN AUX NUL COM1..9
  LPT1..9`, case-insensitive, with or without extension), enforce a max length, and fall back to a
  generated name if nothing survives. Preserve a sanitized original extension when present, otherwise
  use `.bin`. On collision, append ` (n)` — never overwrite. `X-Filename` is percent-encoded UTF-8;
  `?filename=` is the fallback; generated names use `upload-<yyyyMMdd-HHmmss>-<4 hex>.bin`.
- **Canonicalize + confine.** After building the destination path, resolve it to a full path and
  assert it is under the receive root (`Path.GetFullPath` + prefix check, same guard style as
  `package-release.ps1`'s `Assert-UnderDirectory`). Defense in depth behind the sanitizer.
- **Atomic writes.** Stream to `<root>\.incoming\<guid>.part`, `fsync`/flush, then rename into place.
  A crashed/aborted upload leaves a `.part`, never a half-written visible file. The `.incoming`
  directory is hidden, and startup deletes any remaining `.part` files because no upload is in flight
  at startup.
- **Receive folder validation.** The root must be writable, must exist or be creatable, must not be a
  system directory, must not be a bare drive root, and must be local. Reject UNC/network roots in the
  MVP. Do not require the folder to be under `%USERPROFILE%`, because Downloads can be legitimately
  redirected. If the root is under `%OneDrive%`, `%OneDriveConsumer%`, or `%OneDriveCommercial%`, warn
  at enable time that received files will sync.
- **No execution, no unzip.** Store bytes as-is. Do not auto-extract archives (zip-bomb / path
  traversal via archive entries). Do not set the executable bit / do anything with the file.
- **Content-Type is advisory only** — never trust it to decide the filename or extension.
- **Off by default, split by risk.** The master "Enable local web service" setting controls whether
  anything listens. Under it, separate "File upload" and "Status page" sub-toggles gate unauthenticated
  write capability and now-playing privacy exposure independently.
- **HTTP only for MVP.** iOS Safari and Shortcuts talk plain `http://` to a LAN host fine. HTTPS with
  a self-signed cert is an iOS-trust rabbit hole — explicitly out of scope for 0.2.
- Timeouts + connection cap from `HttpServer` day one (house rule 2).
- **Plain rejection text.** Return short text bodies because Shortcuts and browsers surface them:
  `413` "This file is larger than the receiver's upload limit (<cap>)."; `507` "Not enough free
  space on the receiving PC."; `503` "The receiver is busy with other uploads. Try again in a
  moment."; `411` "This upload needs a Content-Length. Use the share shortcut or the upload page.";
  `403` "File upload is turned off on this receiver."

### Discovery / UX

- Advertise `_http._tcp.local.` via the existing `MdnsPublisher` only when the local web service is
  enabled. The instance name is `<receiver name> Files`; TXT is `path=/` only. Do not advertise
  whether upload/status are enabled, because that gives the LAN a targeting hint without helping the
  user. iOS won't auto-open it, so the primary affordance is: **tray/diagnostics shows the URL**
  `http://<lan-ip>:<port>/`.
- **QR code** of that URL is high-value (point the phone camera, tap the notification). A QR encoder
  is ~a few hundred lines of well-specified code and fits the zero-dep ethos, but it is deferred out
  of P6.3. MVP shows the URL text. If built later, put it in Core (`Http/QrCodeEncoder.cs`, pure,
  fully unit-testable against known vectors) and render in the host.
- **iOS Shortcut recipe** (document in README + ship an importable `.shortcut` if practical):
  `Get Contents of URL` → Method `PUT` → URL `http://<pc>:<port>/upload` → Headers
  `X-Filename: <name>` → Request Body: `File`. Trigger from the share sheet.

### Testing

- `FileNameSanitizer`: a large table of hostile inputs (traversal `../../etc`, `..\\..\\`, reserved
  `CON`, `com1.txt`, trailing-dot `evil.`, unicode RTL/zero-width, overlong, empty, all-illegal) →
  assert each maps to a safe basename confined to the root.
- `MultipartFormReader`: the review artifact in `docs/design/p6-multipart-parser-review.md` records
  the streaming state machine, hostile-body table, and threat-model checklist. The user-facing POST
  route streams only its first file part to the host staging file; later file parts are not read or
  stored and the response says so.
- `HttpMessageReader`: reuse the RTSP reader's oversized-Content-Length and stalled-read timeout
  tests, adapted. Include missing `Content-Length` (`411`), conflicting length (`400`), and disabled
  upload (`403`).
- Integration (loopback, like `RtspIntegrationSmokeTests`): PUT raw bytes → assert file on disk byte-
  equal; oversize → `413` and no file; insufficient free-space path → `507`; traversal filename →
  stored safely; concurrent upload cap and aggregate reservation honored.
- Register all in `Program.cs`.

### Deferred work

- Chunked upload support.
- QR code rendering.

---

## P6.2 Discovery self-diagnosis

### What / why

"iPhone can't see the receiver" is the #1 first-run failure. Turn manual troubleshooting into a
button: inspect the common causes, report structured findings, and offer a one-click firewall fix.

### Where it lives

- **Core** — the *verdict logic* and the finding model (pure, testable):
  - `src/WinAirReceiver.Core/Diagnostics/DiscoveryDiagnosis.cs` — takes probe inputs, returns
    findings. No COM, no OS calls.
  - `DiscoveryFinding` model: `Severity { Ok, Info, Warning, Blocker }`, human message, optional
    `FixAction` id.
- **Windows** — the probes (COM/OS), behind Core interfaces:
  - `IFirewallInspector` → `HNetCfg.FwPolicy2` COM.
  - `INetworkCategoryProbe` → `INetworkListManager` (NLM) COM.
  - `IUdpPortProbe` / `IInterfaceEnumerator` → `System.Net.NetworkInformation`.
  - `FirewallRepair` → elevated rule add.

### Checks (each → a `DiscoveryFinding`)

1. **Firewall rule for the exe.** Enumerate `INetFwPolicy2.Rules`, match by application path ==
   current exe, direction inbound, enabled, and enabled for the *current* profile. Reading rules
   does not need admin. Missing/disabled → `Blocker` with a `FixAction`.
2. **Active network category.** NLM `GetNetworkConnections` → `IsConnectedToInternet` / category
   (Public/Private/Domain). Public → Windows blocks inbound by default → `Warning` (can't silently
   re-categorize; guide the user).
3. **UDP 5353 reachability.** `IPGlobalProperties.GetActiveUdpListeners()`. Note nuance: mDNS is
   multicast and coexists with Apple Bonjour / iTunes via `SO_REUSEADDR` — **do not** flag "another
   listener exists" as an error. Flag only if *our* bind actually failed (surface from the mDNS
   publisher's real bind result, not a naive port scan). Avoid false positives here; a noisy
   diagnostic is worse than none.
4. **Interface / subnet sanity.** Enumerate up IPv4 interfaces. Flag when advertising is happening
   only on virtual adapters (Hyper-V vEthernet, WSL, VPN TAP, VirtualBox) which commonly break LAN
   discovery. If a sender has connected before, we know its IP (`remoteIp` from RTSP) → check it
   shares a subnet with an advertised interface. If no sender yet, say so — this check is partial by
   nature; document the limitation rather than guessing.
5. **RTSP port 5000 bindable.** Confirm the receiver actually bound (from runtime state), not a
   guess.

### One-click firewall repair

- Adding a rule needs elevation. Build a **program-scoped** rule (not port-scoped) so it covers the
  dynamic RTP UDP ports automatically:
  `netsh advfirewall firewall add rule name="WinAirReceiver" dir=in action=allow program="<exe>" enable=yes profile=private`
  (add the UDP 5353 + TCP 5000 as belt-and-suspenders if desired). Prefer invoking `INetFwRule` via
  an elevated path over shelling `netsh` if it's cleaner, but `netsh` is fine and legible.
- Elevate via `ShellExecute` verb `runas` (UAC prompt) on a tiny self-invocation
  (`--apply-firewall-rule`) — do **not** require the whole app to run elevated.
- **Idempotent:** check-before-add, deterministic rule name, so re-runs don't duplicate.
- Surface the bound exe path — the rule is path-specific and goes stale if the portable exe moves.

### Security / caveats

- Never run the app elevated by default; only the repair self-invocation elevates.
- COM lifetime like WASAPI (release interfaces; wrap in try/finally). NLM/firewall COM can throw on
  locked-down/enterprise machines — wide catch per check, degrade each finding to "couldn't
  determine" rather than crashing the diagnosis.
- Third-party firewalls (not Windows Firewall): detect the Windows Firewall service state; if a
  third-party product owns filtering, say so and stop — we can't manage it.

### Testing

- `DiscoveryDiagnosis` verdict logic with fake probe inputs: each check → each severity; the
  subnet-match and virtual-adapter classification are pure functions over synthetic `IPAddress` /
  interface descriptors → table tests.
- COM probes + elevation: manual smoke script (`scripts/p6-discovery-smoke.cmd`), not unit-tested.

### Decision points

- Implemented fix uses a program-scoped Private-profile Windows Firewall rule only. It does not add
  explicit TCP/UDP port rules in the MVP; the program rule covers RTSP, mDNS, HTTP, and dynamic RTP
  traffic for the selected executable path.

---

## P6.3 Local web status page

### What / why

A zero-install status/upload page served by P6.1's HTTP server: open `http://<pc>:<port>/` on any
device to see receiver state + now-playing and to upload files. This is the piece most likely to get
a follow-up pass from a frontend specialist — build it functional and self-contained; polish later.

### Endpoints (all on the P6.1 server)

- `GET /` → the page (single self-contained HTML document).
- `GET /api/status` → JSON: `{ running, faulted, faultCategory, receiverName, senderConnected,
  nowPlaying: { title, artist, album, hasArtwork, durationSeconds, positionSeconds }, volume, muted,
  upload: { enabled, maxBytes } }`. **Through the redactor** — no keys/passwords/authorization ever.
  Do not expose sender IP or selected local address on the unauthenticated page.
- `GET /api/artwork` → current artwork bytes + `Content-Type`, `404` when none. Use `ETag` as the
  SHA-256 of the bytes and `Cache-Control: no-cache` so clients can revalidate and receive `304`.
- `PUT|POST /upload` → P6.1.

### Frontend approach

- **One self-contained `.htm`**, inline CSS + vanilla JS, **no build step, no CDN, no framework** —
  it must work offline on a LAN with no internet. Ship it as an `<EmbeddedResource>` in the host (or
  Core) and serve from memory, so single-file publish keeps working.
- Poll `/api/status` every 1–2 s; render receiver state, now-playing card (title/artist/album,
  `<img src="/api/artwork">`, progress bar from position/duration), and volume indicator. The upload
  control uses `<input type=file>` + `XMLHttpRequest` with `FormData` to `POST /upload`; the server
  stores the first selected file part. A no-JS form fallback remains deferred.
- Keep DOM/IDs stable and semantic so a later visual pass can restyle without touching logic.
- Required copy: upload area says "Files are saved on this PC (<receiver name>). Max <cap>."; status
  footer says "This page shows what's currently playing and is visible to anyone on your local
  network."

### Security / privacy

- Serving now-playing + artwork unauthenticated on the LAN is a **privacy exposure** — gate it behind
  the status-page sub-toggle, default off. File upload is a separate sub-toggle.
- Status JSON goes through the redactor; artwork is already non-secret bytes but never expose the
  file *path*. Fault details are reduced to `faulted: true` and a sanitized category, not raw
  exception text.
- Set conservative headers: `Cache-Control: no-cache` where ETags are useful,
  `Cache-Control: no-store` for status JSON if it carries changing state without an ETag, and
  `Content-Security-Policy` tight (`default-src 'self'`), no third-party origins.
- Master off means no listener. Master on + status off + upload on serves a minimal upload-only `/`
  page. Master on + status on + upload off serves the status page and returns explanatory `403` from
  upload routes.

### Testing

- `/api/status` projection: assert it never contains password/key/authorization fields, sender IP,
  local address, or raw exception text.
- Serve `/` and assert the embedded page loads in both status+upload and upload-only modes; browser
  upload uses multipart `POST` and raw `PUT` remains available for Shortcuts. `/api/artwork` covers
  `404`, `ETag`, and `304`.

### Note for the maintainer

You flagged the frontend as something you'll likely take over. This spec is deliberately structured
so Codex can produce a *working* page (correct endpoints, polling, upload, semantic DOM) that a later
visual/UX pass replaces the CSS/layout of without re-touching the JS logic or the API. Keep the
API contract above stable and the frontend will be swappable.

---

## P6.4 Headless / portable docs

Mostly documentation (`docs/headless.md` + README pointer), but with real technical substance to get
right:

- **Portable mode:** run the exe with `--config-dir .\data` (Poc host already supports config dir)
  next to the exe → fully portable, settings/logs beside the binary. Document it.
- **Auto-start:** Startup-folder shortcut *or* Task Scheduler logon trigger for the **tray** app.
- **Do NOT run as a Windows Service.** Session-0 isolation means a service has no interactive audio
  session → WASAPI render endpoint is unavailable. Document this as a hard limitation so nobody
  wastes a day on it. The tray app under an auto-login interactive session is the supported headless
  path.
- **DPAPI caveat:** the saved AirPlay password is DPAPI `CurrentUser`-scoped. A portable copy carried
  to another machine/user will *not* decrypt it (by design). Document that the password must be
  re-entered on a new user/machine.

---

## P6.5 Carried security items

These are already approved (0.1.0 audit + the key decision). They land in 0.2 so the security story
is coherent in one version. Specs are compact because the audit already justifies them.

- **Embed the well-known RAOP key as built-in default.** Store the base64 as a source constant in
  Core at `src/WinAirReceiver.Core/Raop/RaopCompatibilityKey.cs`, with a file-top note that it is a
  public compatibility key intentionally committed and not a user secret. Load order is configured
  `RaopKeyFile` first, otherwise bundled compatibility key. If a configured external key is missing,
  unreadable, or malformed, startup fails with a clear recovery message telling the user to clear the
  setting to fall back. The bundled key failing to load is a build bug and also fails loud. Logs may
  include `raopKeySource = "external_file" | "bundled_compat"` and key byte length, but never path,
  base64, or hash. Diagnostics include whether the bundled compatibility key is active.
- **RAOP key packaging and migration.** Keep release-package forbidden staged-file tokens; the key is
  compiled into the exe, not shipped as a loose `.b64`. Add manifest line `bundledCompatKey=True` and
  document that `secretsExcluded=True` means user secrets/config/logs are excluded. Remove
  `DevelopmentRaopKeyAutoDetect`, ignore the old JSON field on load, and increment settings version
  to 3. Provenance/legal wording is a maintainer text pass; leave a marked placeholder rather than
  inventing wording.
- **Digest nonce single-use** (audit M1): delete a nonce only after successful digest auth. Failed
  attempts keep the nonce valid until expiry so an attacker cannot burn a legitimate nonce. Do not add
  nonce-count tracking in this phase, and do not bind nonce lifetime to a single TCP connection.
- **Remove the `Basic` auth branch** (audit M2): `RtspDigestAuthenticator.AuthenticateBasic` is dead
  attack surface (plaintext-password acceptance path). Delete it and its `Basic` scheme dispatch. A
  correct password in a Basic header must not authenticate; it should fall through the existing
  unsupported-scheme challenge path.
- **RTSP concurrent-connection cap** (audit M3): bound `Task.Run(HandleClientAsync)` fan-out in
  `RtspServer.RunAsync` (semaphore / max sessions). Default max active RTSP clients is 16. On overflow,
  log a structured warning and immediately close the accepted TCP client; do not read the request or
  construct a `503`.
- **WinForms global exception handlers** (audit M5): install `Application.ThreadException` +
  `AppDomain.CurrentUnhandledException`; route auto-start through a wrapper that reports instead of
  fire-and-forget async-void; widen the too-narrow catches in `ReceiverHost` (`UnauthorizedAccess`
  on protected config dir / key file). Do not auto-export diagnostics on crash. Log/show the error and
  offer user-triggered export. Before logging is available, write redacted `fatal-error.txt` to the
  data folder, falling back to `%TEMP%\WinAirReceiver-fatal.txt`.
- **Settings-layer validation** (audit L7): receiver name length / label rules and RTSP port range,
  validated/truncated at the settings boundary so a bad value can't make the receiver Faulted at
  startup. Receiver name is trimmed, control characters stripped, non-empty, and capped at 63 bytes
  of UTF-8 without splitting a multibyte character because it becomes a DNS-SD label. Ports below
  1024 are allowed with a warning. Invalid loaded settings run on safe defaults and surface a visible
  diagnostics/tray error; do not silently overwrite the user's file.
- **Assembly version stamping** (audit §7): add `<Version>` (or pass `-p:Version=` in publish) so the
  exe stops reporting `1.0.0.0`. `Directory.Build.props` provides the default `<Version>`, package
  scripts can override with `-p:Version=`, `AssemblyVersion` stays `major.minor.0.0`, and
  `FileVersion` / `InformationalVersion` use the full release version.

Each gets or extends a test (the wrong-password negative already landed in 0.1.0; add nonce-replay
rejected, Basic-removed, connection-cap honored, UTF-8 byte truncation, version stamping, and bundled
key load/hash/decrypt-vector coverage).
