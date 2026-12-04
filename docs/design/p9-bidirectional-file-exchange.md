# P9 — Bidirectional LAN File Exchange (0.4)

Status: **implementation specification; current execution priority as of 2026-07-23**.

Maintainer update (2026-09-06): simplify the file-exchange entry and allow short, user-chosen join
codes for temporary LAN use. Use six random decimal digits by default; allow 4–12 ASCII letters
or digits, case-insensitive. Retain expiry, rate limits, direct-token strength, and memory-only
storage. A deliberately reused custom code admits the current session; old direct URLs still fail.

P9 runs before the remaining external-target qualification in P8.3. The already implemented P6
receive path remains supported. This phase extends it into a practical two-way workflow:

- phone/browser/Shortcut → Windows: receive files, using the existing streaming upload foundation;
- Windows → phone/browser/another PC: share explicitly selected files through temporary download
  links;
- one temporary exchange page may expose both directions without exposing arbitrary local folders.

This document is deliberately more prescriptive than the earlier phase docs. It is intended to be
handed to an implementation model that may not infer missing architecture or security constraints.
Do not replace a confirmed choice below with a different design merely because the alternative is
shorter to code.

Related execution documents:

- [P9 Week 1 — Domain and security foundation](../p9-week1-plan.md)
- [P9 Week 2 — Streaming HTTP download](../p9-week2-plan.md)
- [P9 Week 3 — Windows and browser exchange UX](../p9-week3-plan.md)
- [P9 Week 4 — Bidirectional integration and real-device acceptance](../p9-week4-plan.md)
- [P9 Week 5 — Hardening and release qualification](../p9-week5-plan.md)
- [P9 test matrix](../p9-test-matrix.md)

---

## 1. Product goal

The user should be able to complete both workflows without installing an iOS application:

1. **Send from iPhone to PC**
   - Open the temporary exchange page in Safari or use the existing Shortcut/raw `PUT` route.
   - Choose a file.
   - WinAirReceiver streams it to the configured receive folder without buffering it in memory.

2. **Send from PC to iPhone or another device**
   - Choose one or more files from the WinAirReceiver tray UI.
   - WinAirReceiver creates a temporary exchange session and displays a LAN URL and join code.
   - Open that page on the other device and download individual files through the browser.

The feature is a LocalSend/AirDrop-style **LAN substitute**, not native AirDrop. It uses ordinary
IPv4 TCP/HTTP on the trusted local network and preserves the single-file, no-runtime-install product
shape.

### Definition of product success

P9 is not complete merely because a loopback `HttpClient` test downloads a byte array. Completion
requires all of the following:

- a real iPhone can upload a file to Windows through Safari;
- a real iPhone can upload through the documented raw `PUT` Shortcut route;
- a real iPhone can download a small file and a large video selected on Windows;
- a second Windows machine can download from the same temporary exchange session;
- downloads are streamed with bounded memory and support `HEAD` plus one byte range;
- unselected files and filesystem paths are never remotely addressable;
- an expired/stopped/replaced session cannot start a new upload or download;
- token values, join codes, full local paths, and file contents do not enter logs or diagnostics;
- the existing AirPlay receiver, status page, and raw upload routes do not regress.

---

## 2. Existing assets to reuse

P9 is an extension, not a second web server.

| Existing asset | Reuse in P9 |
|---|---|
| `Core/Http/HttpServer.cs` | Same `TcpListener`, connection cap, request timeout, routing, logging boundary |
| `HttpMessageReader` / `HttpBodyStream` | Existing bounded header/body-prefix handling and streaming request body |
| `MultipartFormReader` | Browser upload into the existing receive folder; do not write another multipart parser |
| `IUploadHandler` / `ReceiveFolderUploadHandler` | Existing disk quota, concurrency, staging, collision and confinement policy |
| `LocalWebPageRenderer` | Visual language and CSP model; keep the exchange page in a separate renderer |
| `_http._tcp.local.` advertisement | Continue advertising the base HTTP service; never multicast a secret URL |
| `NetworkInterfaceSelection` | Select the primary IPv4 URL and report alternative advertised interfaces |
| `SensitiveLogRedactor` | Add exchange-token/code/path field names and regression tests |
| Windows settings store | Persist non-secret preferences only; exchange sessions themselves are ephemeral |
| P5 release scripts | Final build, publish, fresh-machine and package verification |

Do not add Kestrel, ASP.NET Core, `HttpListener`, a QR NuGet package, a MIME NuGet package, or a
JavaScript CDN. The existing zero-third-party-dependency rule remains in force.

---

## 3. Scope and non-goals

### 3.1 Required in P9

- Select multiple individual files from Windows.
- One active temporary exchange session per WinAirReceiver process.
- A high-entropy bearer URL for direct entry/copying.
- A shorter join code for manual phone entry, protected by strict rate limits.
- A server-rendered, mobile-friendly page listing selected files.
- Full-file `GET`, metadata-only `HEAD`, and one RFC 7233-style byte range.
- Browser upload within the temporary token-protected exchange session.
- Preserve the existing raw `PUT /upload` Shortcut API and its independent persistent toggle.
- Explicit Stop Sharing action, automatic expiry, and replacement invalidation.
- Bounded concurrent downloads and stalled-write timeout.
- Real-device acceptance evidence and release-package regression.

### 3.2 Deferred beyond P9

- Native AirDrop/AWDL integration.
- Internet relay, NAT traversal, accounts, cloud storage, or remote access.
- TLS certificate generation or public CA integration.
- Folder browsing or exposing a filesystem root.
- Folder upload, directory download, or automatic ZIP generation.
- Multiple HTTP ranges / `multipart/byteranges`.
- Background transfer after the WinAirReceiver process exits.
- Permanent public links, link databases, or remembered share history.
- File mutation/deletion through the browser.
- Inline media streaming/player mode; downloads use `Content-Disposition: attachment`.
- Bandwidth shaping, per-user accounts, and resumable uploads.
- A general-purpose WebDAV/SMB server.

### 3.3 Optional polish that must not block the first working slice

- Locally generated QR code for the direct URL.
- Server-side live transfer progress in the Windows dialog.
- Lazy SHA-256 display.
- A “Download all” archive.

The Windows dialog must always show a copyable URL and join code, so failure to finish QR generation
does not block the core file-transfer release.

---

## 4. Confirmed defaults and limits

These values are part of the specification. Put them in named constants and test their boundaries.

| Setting | Default / hard rule |
|---|---|
| Active exchange sessions | Exactly 1 |
| Direct session token | 24 random bytes, base64url without padding (32 ASCII characters) |
| Per-file public id | 12 random bytes, base64url without padding (16 ASCII characters) |
| Manual join code | 6 random digits by default; optional 4–12 ASCII letters/digits, case-insensitive |
| Session lifetime | 60 minutes from creation; user may stop sooner |
| Replacement | Prior token expires immediately; regenerate automatic code or deliberately reuse custom code |
| Maximum selected files | 100 |
| Maximum outbound file size | 64 GiB hard ceiling per file |
| Concurrent downloads | 4 per process |
| Existing concurrent uploads | Keep current default 3 and existing free-space reservation rules |
| HTTP clients | Keep current server cap 16 unless measured evidence requires a change |
| Stream buffer | 128 KiB pooled/fixed buffer; never proportional to file length |
| Per-write idle timeout | 30 seconds; reset for each successful network write |
| Failed join-code attempts | 5 per remote IP per minute and 50 globally per minute |
| Address family | Validated default IPv4 path; do not enable default IPv6 as part of P9 |

An already-open download lease may finish after the session expires or the user clicks Stop. No new
lease may begin. This avoids corrupting a large file halfway through while still closing the sharing
surface immediately for new requests.

---

## 5. Architecture and ownership

```text
TrayApplicationContext
  ├─ FileExchangeCoordinator (ephemeral session + UI-facing state)
  │    └─ implements IFileExchangeProvider (Core contract)
  ├─ FileExchangeForm (select/list/start/stop/copy/join code)
  └─ ReceiverHost
       └─ HttpServer
            ├─ existing /, /api/status, /api/artwork, /upload
            └─ new /x/{token}/... routes
                 ├─ manifest/page from IFileExchangeProvider
                 ├─ streaming file lease from IFileExchangeProvider
                 └─ existing IUploadHandler for token-authorized browser upload
```

### 5.1 Lifetime decision

`FileExchangeCoordinator` is created by `TrayApplicationContext` and passed to `ReceiverHost`.
It must outlive individual `ReceiverRuntime` instances so a conservative network-change restart does
not silently forget the selected files. A restarted `HttpServer` receives the same provider object.

The session is never serialized to `settings.json`. Process exit, explicit stop, or starting a new
session clears it. Persisting paths/tokens would turn a temporary share into an accidental permanent
server and is forbidden.

### 5.2 Current runtime boundary

For P9, file exchange continues to run inside `ReceiverHost` with the existing local HTTP service.
Starting an exchange therefore ensures the receiver/local web runtime is running. Do not perform a
large refactor to split HTTP into a second service merely for architectural purity. A later phase may
decouple them if users need file exchange while AirPlay is explicitly stopped.

### 5.3 Core contracts

Add host-neutral contracts under `src/WinAirReceiver.Core/Http/` (names may be adjusted only to match
surrounding style):

```csharp
public interface IFileExchangeProvider
{
    FileExchangeSnapshot? TryGetSnapshot(string token, DateTimeOffset now);

    ValueTask<FileExchangeOpenResult> OpenReadAsync(
        string token,
        string fileId,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    JoinCodeRedemptionResult RedeemJoinCode(
        string code,
        string? remoteIp,
        DateTimeOffset now);
}

public sealed record FileExchangeSnapshot(
    string SessionId,
    DateTimeOffset ExpiresAt,
    bool AllowUploads,
    IReadOnlyList<SharedFileSnapshot> Files);

public sealed record SharedFileSnapshot(
    string FileId,
    string DisplayName,
    long Length,
    DateTimeOffset LastWriteTimeUtc);
```

`OpenReadAsync` must return a result union, not throw for ordinary `NotFound`, `Expired`, `Changed`,
`TooManyDownloads`, or `Unavailable` outcomes. A successful result owns a `SharedFileReadLease` with
a readable `Stream`, exact length, display name, and last-write timestamp. The lease is async-
disposable and decrements the coordinator’s active-download count when disposed.

The Core contract never contains a full filesystem path. Only the Windows implementation knows the
path selected in `OpenFileDialog`.

### 5.4 Windows implementation

Add a new host directory:

```text
src/WinAirReceiver.Windows/FileExchange/
  FileExchangeCoordinator.cs
  FileExchangeForm.cs
  FileExchangeUrlBuilder.cs
  SharedFileSelection.cs
  JoinCodeRateLimiter.cs
```

The coordinator owns an immutable current-session snapshot behind a small lock. Never hold that lock
while opening a file, reading the filesystem, writing HTTP, showing UI, or logging.

---

## 6. Session model and state transitions

### 6.1 Starting a session

1. User opens **File exchange...** from the tray.
2. `OpenFileDialog.Multiselect = true` selects zero to 100 outbound files. Zero files is allowed for
   a receive-only temporary exchange.
3. Validate every selected file before publishing anything:
   - absolute path from the dialog;
   - regular existing file, not a directory;
   - length `0..64 GiB`;
   - safe display name derived from `Path.GetFileName` and the existing filename sanitizer;
   - capture length and `LastWriteTimeUtc` for later change detection.
4. User chooses whether the temporary page may upload back to the configured receive folder. Default
   is on for the bidirectional workflow.
5. Generate token and per-file ids with `RandomNumberGenerator.GetBytes`; generate or accept the
   join code under §10.1, then set session id and expiry. Never derive generated credentials from
   `Random`, timestamps, file hashes, or sequential ids.
6. Atomically replace the old session.
7. Ensure `LocalWebServiceEnabled` is true, save that non-secret setting, and restart/start the
   receiver only if needed. Do not enable the persistent raw upload toggle automatically.
8. Build the URL from the runtime’s selected private IPv4 address and configured HTTP port.

### 6.2 Active session

- Snapshot reads are lock-short and allocation-bounded.
- A valid token can render the exchange page.
- A valid token and file id can acquire a download lease if under the concurrency cap.
- A valid token can use the exchange-specific multipart upload route only when `AllowUploads=true`.
- The persistent `/upload` route continues to obey `FileUploadEnabled` independently.

### 6.3 Stop, expiry and replacement

- Stop/replacement invalidates the old direct token and prevents new leases through it immediately.
  Replacement generates a new automatic code; a deliberately reused custom code joins the new session.
- Expiry is checked against an injected clock at every snapshot/open/redeem operation. Do not depend
  only on a background timer.
- Existing leases retain their already-open stream and finish normally.
- UI state becomes Stopped or Expired; no full path is copied into diagnostics.
- A network address change does not generate a new token, but the displayed URL must refresh to the
  new primary address.

### 6.4 File changed or deleted after selection

At download time:

1. Open the selected path for asynchronous sequential read with read sharing.
2. Read length and last-write metadata again.
3. If either differs from the registered snapshot, dispose the stream and return `410 Gone` with
   “This shared file changed; share it again.”
4. If the file disappeared, return the same non-revealing `410` result.

Do not silently send a different file that later appeared at the same path.

---

## 7. HTTP contract

All token/id path segments are ASCII and case-sensitive. Do not run them through a case-insensitive
route dictionary. Validate exact length and the base64url alphabet before provider lookup.

| Method | Route | Purpose | Authorization |
|---|---|---|---|
| `GET` | `/` | Existing status/upload page; when a session exists it may also show a join-code form | Existing gates; no file metadata |
| `POST` | `/exchange/join` | Redeem the short code and issue `303` to the direct secret URL | Rate-limited code |
| `GET` | `/x/{token}/` | Render selected files and optional upload form | Direct session token |
| `GET` | `/x/{token}/files/{fileId}/{name}` | Stream a complete file or one range | Token + opaque file id |
| `HEAD` | `/x/{token}/files/{fileId}/{name}` | Same headers as GET, no body | Token + opaque file id |
| `POST` | `/x/{token}/upload` | Reuse existing multipart reader/receive handler | Token + session `AllowUploads` |

The trailing `{name}` is presentation only. Routing is by opaque `fileId`; never turn the URL name
into a filesystem path. A wrong/missing name may redirect to the canonical escaped display name or
serve the same attachment, but it must not select another file.

### 7.1 Status behavior

- Invalid, expired, stopped or replaced token: `404 Not Found`. Do not distinguish these cases to an
  unauthenticated caller.
- Unknown file id under a valid session: `404`.
- Selected file changed/deleted: `410 Gone`.
- Download concurrency full: `429 Too Many Requests` with `Retry-After: 2`.
- Unsupported method: `405` with an exact `Allow` header.
- Multiple or malformed Range: `416 Range Not Satisfiable` with
  `Content-Range: bytes */<length>`.
- Token-valid upload disabled for the session: explanatory `403`.
- Existing receive-handler outcomes keep their current `400/409/503/507` mapping; `429` is reserved
  here for the P9 outbound download-lease cap.

### 7.2 Required response headers

Every exchange page and file response:

- `Cache-Control: no-store`
- `Referrer-Policy: no-referrer`
- `X-Content-Type-Options: nosniff`
- `X-Frame-Options: DENY`
- a CSP at least as strict as the existing local page; for the no-JavaScript exchange page use
  `default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; form-action 'self';`
  `base-uri 'none'; frame-ancestors 'none'`
- `Connection: close` for the current one-request-per-connection server model

File responses additionally include:

- exact `Content-Length` for the selected full/range length;
- `Content-Type: application/octet-stream` unless a small audited extension map chooses a safer
  type; unknown always stays octet-stream;
- `Content-Disposition: attachment` with both an ASCII fallback `filename=` and UTF-8
  `filename*=UTF-8''...`;
- `Accept-Ranges: bytes`;
- `Last-Modified` from the registered snapshot;
- `Content-Range` for `206` responses.

Header values must reject CR/LF. Reuse the existing filename sanitizer and add a dedicated
`ContentDispositionFormatter` with Unicode/quote/control-character tests.

### 7.3 Range support

Support exactly one range:

- `bytes=0-99`
- `bytes=100-`
- `bytes=-500`

Rules:

- use `long.TryParse` with invariant culture and checked bounds;
- suffix length larger than file length resolves to the full file;
- start at or beyond length is unsatisfiable;
- end is clamped to `length - 1`;
- reject comma/multiple ranges instead of constructing multipart output;
- a zero-length file ignores Range and returns normal `200`/`HEAD` with length zero.

Put parsing in a pure `HttpByteRangeParser` and exhaust its edge cases before file I/O is connected.

---

## 8. Streaming response refactor

The current `HttpResponse` stores `byte[] Body`, and `WriteResponseAsync` derives Content-Length from
that array. It is forbidden to read a shared file into this body.

Introduce a narrow streaming-body abstraction while preserving all existing buffered helpers:

```csharp
internal interface IHttpResponseBody : IAsyncDisposable
{
    long Length { get; }

    ValueTask WriteToAsync(Stream destination, CancellationToken cancellationToken);
}
```

Recommended minimal evolution:

- keep `HttpResponse.Text/Html/Json/Bytes/Empty` behavior unchanged;
- add an optional internal streaming body and a `ContentLength` property;
- add a `SuppressBody` flag for `HEAD` while retaining the GET Content-Length;
- add one `HttpResponse.Stream(...)` factory that takes ownership of a successful read lease;
- make `HandleClientAsync` dispose the response/body in `finally`/`await using`;
- make `WriteResponseAsync` write headers first, then call the body only when not suppressed.
- contain `IOException`, `SocketException`, cancellation, and unexpected body failures at the
  per-client task boundary; log one sanitized failure, do not attempt a second response after any
  header/body bytes were sent, and do not leave a faulted fire-and-forget task unobserved.

The file body:

- seeks once to the accepted range start;
- copies exactly the accepted length using a fixed 128 KiB buffer;
- treats early EOF as an I/O failure and logs only safe metadata;
- resets a 30-second linked cancellation deadline for each read/write iteration;
- relies on async socket backpressure, never queues the whole file;
- returns the buffer and disposes the file lease on every path.

Do not refactor request-body handling and response streaming in the same commit/unit unless a test
forces it. P6 upload is already working and should remain untouched while the response seam lands.

---

## 9. Bidirectional upload integration

The exchange page uses the already-audited `MultipartFormReader` and `ReceiveFolderUploadHandler`.
There must not be a second upload parser or a second save policy.

Current `ReceiverHost` constructs a real receive handler only when persistent `FileUploadEnabled` is
on. P9 changes that wiring:

- when the local HTTP service is running, construct the real receive handler once;
- `/upload` remains gated by persistent `FileUploadEnabled` exactly as before;
- `/x/{token}/upload` is gated by valid session token plus ephemeral `AllowUploads`;
- both routes call the same handler, caps, `.incoming` staging and atomic rename behavior;
- canceled or disconnected uploads remove incomplete staging files and release reservations;
  startup cleanup remains the fallback for an interrupted process;
- starting a temporary exchange must not silently turn on permanent unauthenticated `/upload`.

The first exchange page should use a standard no-JavaScript multipart `<form>` for reliability. A
progress-enhanced XHR form may be layered on afterward, but the basic upload must work with JavaScript
disabled and must not change the server contract.

---

## 10. Join code and URL entry

The direct token URL is the authoritative credential. The manual join code is only a rate-limited
way to obtain a redirect to that URL.

### 10.1 Join-code generation

- Generate six decimal digits with `RandomNumberGenerator.GetInt32`, retaining leading zeros.
- Allow a user-supplied 4–12-character ASCII alphanumeric code before starting a session.
- Display the code without added separators; normalize ASCII hyphens/spaces and case on input.
- Store it only in the in-memory session; never settings or logs.

### 10.2 Redemption

- `POST /exchange/join` accepts only `application/x-www-form-urlencoded` with a body cap of 1 KiB.
- Add a tiny form parser that accepts exactly one `code` field; duplicate/unknown fields are rejected.
- Apply per-IP and global rate limits before code comparison.
- Compare normalized code and length in cleared, fixed-size buffers using fixed-time comparison.
- On success, return `303 See Other` to `/x/{token}/` with `Cache-Control: no-store`.
- On failure, return one generic message; never reveal expired vs mistyped.

### 10.3 QR option

QR generation is high-value for phone use but is isolated after direct URL/code flow works. If
implemented in P9, use a small in-repo pure encoder and render a bitmap/SVG locally. Do not use an
online QR endpoint or CDN. Exact encoder vectors and round-trip scanning are required. If the QR
slice threatens the core release, ship URL + join code first and retain QR as the first polish task.

---

## 11. Windows UX

### 11.1 Tray changes

Use one direct file-exchange entry and group advanced settings:

```text
File exchange...                (one direct entry)
  Window: connect / share files / received files and folder / stop
Settings
  Local web (advanced)
    Enable local web service
    Persistent Shortcut upload
    Enable status page
```

The old local-web/status settings may remain in an Advanced/Local web submenu; do not remove user
control in P9.

### 11.2 FileExchangeForm

Required controls:

- Add files (multi-select), Remove selected;
- selected file table: display name and human-readable size only, never full path in a tooltip;
- “Allow uploads back to this PC” checkbox, default on for the temporary session;
- Start sharing / Update sharing / Stop;
- base LAN address with a Copy link button for the direct URL;
- join code with Copy code button, editable while stopped; visible automatic/custom-code hint;
- expiry countdown and active-download count;
- last received file, size and time, plus current receive folder with Open folder / Change buttons;
- desktop receipt notification after successful storage, without persisting receipt history;
- optional QR panel.

All coordinator events must be marshalled onto the WinForms UI context. Never update controls from
an HTTP worker task. Dispose timers, images, and event handlers when the form closes.

### 11.3 Network changes

The coordinator retains its token/file selection across the existing receiver restart. After a
network change:

- rebuild the displayed URL from `ReceiverHost.LocalAddress`;
- clearly mark the old copied URL as stale;
- do not claim an active share is reachable until the HTTP listener is running again;
- do not regenerate token/code solely because the IP changed.

### 11.4 Error language

Translate expected failures into user actions:

- local web service could not start → suggest Diagnostics/firewall;
- selected file changed → “Share it again”;
- no private IPv4 address → “Connect this PC to the same private LAN”;
- receive folder unavailable → offer Change receive folder;
- download cap reached → “Four downloads are already active; retry shortly.”

Do not show raw stack traces, HRESULTs, socket endpoints, token values, or full paths in errors.

---

## 12. mDNS and network behavior

- Continue using the existing `_http._tcp.local.` profile and configured HTTP port.
- Keep TXT `path=/` or a non-secret `/exchange` landing path.
- **Never publish `/x/{token}/`, join code, file names, counts, sizes, or session state in multicast
  TXT records.** Anyone on the LAN can observe mDNS.
- Use the existing selected primary private IPv4 address for the default URL.
- If automatic selection advertises multiple private IPv4 interfaces, the Windows form may list
  alternative base URLs, but one is visually primary.
- Do not broaden default IPv6 behavior in this phase.
- A public Windows network profile should show a warning; do not silently change firewall scope to
  Public.

---

## 13. Settings and migration

Persist only preferences that are safe and useful across runs:

- existing `HttpPort`, `ReceiveFolder`, `MaxUploadBytes`, `MaxConcurrentUploads`;
- optional `DefaultExchangeAllowsUploads` (default true) if the UI needs it;
- optional `DefaultExchangeLifetimeMinutes`, validated to a narrow range such as 5–480.

Never persist:

- session token or join code;
- selected file list or full paths;
- session id;
- active client addresses;
- download history.

Settings migration must preserve all current P6/P7/P8 values. Add migration/reset smoke assertions
only for new persisted preferences. A reset or application exit stops the active session.

---

## 14. Logging, diagnostics and observability

Add `LogStages.FileExchange` rather than overloading `FileReceive` for outbound transfers.

Allowed structured fields:

- event name;
- selected file count and aggregate bytes;
- declared/served byte count;
- full vs range boolean and range length;
- active download count;
- session age/remaining minutes;
- safe result/reason enum;
- remote IP under the existing structured logger policy.

Forbidden fields:

- token, join code, direct share URL;
- raw/canonical request path for `/x/...` or `/exchange/join`;
- full local path;
- file name/title by default;
- file bytes, hashes by default, query/body values;
- form code or redirect Location.

The current `HttpServer` logs `request.Path` before routing. Before any secret path is enabled, add a
`HttpRouteLogSanitizer` that maps it to stable templates such as:

- `/x/{token}`
- `/x/{token}/files/{fileId}`
- `/x/{token}/upload`
- `/exchange/join`

Use the sanitized route for request, response and exception events. Add a regression test feeding a
known token/code/path and assert none appears in formatted JSONL or diagnostics export.

Suggested events:

- `file_exchange_started`
- `file_exchange_stopped`
- `file_exchange_expired`
- `file_exchange_replaced`
- `file_exchange_join_succeeded` / `file_exchange_join_rejected`
- `file_download_started` / `file_download_completed` / `file_download_failed`
- `file_download_rejected`
- `file_exchange_upload_completed` / `file_exchange_upload_rejected`

Do not log every 128 KiB chunk. Progress is an in-memory UI metric, not a hot-path log stream.

---

## 15. Security checklist

The implementing model must check every item before calling a slice complete.

### Authorization and exposure

- [ ] Only user-selected files have opaque ids.
- [ ] No API accepts a local path, relative path, drive letter, UNC path, or filename as authority.
- [ ] Token and id formats are length/alphabet bounded before lookup.
- [ ] Invalid/expired tokens return the same external result.
- [ ] Join attempts are rate-limited and comparisons do not early-exit on matching prefixes.
- [ ] Replacement/stop invalidates new operations immediately.
- [ ] mDNS never publishes credentials or file metadata.

### Resource bounds

- [ ] No response body is allocated from file length.
- [ ] Range arithmetic uses checked `long` bounds.
- [ ] File count, file size, connections and concurrent leases are capped.
- [ ] Stalled network writes time out without killing the listener.
- [ ] Every file/response/lease/buffer is disposed on success, cancellation and exception.
- [ ] Join form body is capped before parsing.

### Browser and header safety

- [ ] Exchange pages have no external scripts/assets/forms.
- [ ] CSP, no-referrer, no-store, nosniff and frame denial are present.
- [ ] Content-Disposition cannot contain CR/LF or unescaped quotes.
- [ ] Display names are HTML/JSON encoded by the appropriate platform serializer.
- [ ] The URL presentation filename is ignored for file selection.

### Privacy and diagnostics

- [ ] No raw secret route is logged before sanitization.
- [ ] No full local path/file content enters logs or exports.
- [ ] Windows UI does not expose full paths in table/tooltips by default.
- [ ] Session state is in memory only.

---

## 16. Automated test strategy

The canonical detailed list is [docs/p9-test-matrix.md](../p9-test-matrix.md). At minimum:

### Pure tests

- token/id/join-code generation and normalization;
- route parser exact lengths, alphabet, case sensitivity and hostile segments;
- join-code rate limiter with fake clock;
- byte range table, including zero-length and `long` boundaries;
- Content-Disposition formatting for ASCII, Chinese, emoji, quotes, CR/LF and empty names;
- session start/replace/expire/stop and active-lease behavior;
- file metadata change detection through a fake file seam where possible;
- safe HTTP route logging/redaction.

### HTTP integration tests

- valid full file download is byte-equal;
- `HEAD` returns GET headers and no body;
- prefix/open/suffix range responses and exact `206` headers;
- malformed/multiple/unsatisfiable ranges return `416` without opening extra files;
- invalid/expired/replaced token cannot list/download/upload;
- file id path traversal strings never reach the provider as paths;
- four downloads accepted, fifth receives `429`, lease release permits retry;
- token-authorized multipart upload reuses the existing handler;
- token upload disabled vs persistent raw upload enabled/disabled combinations;
- large synthetic stream proves bounded-copy behavior without a matching-size allocation;
- stalled/cancelled client disposes lease and keeps server usable;
- token/code/path absence from JSONL.

### Windows smoke

- settings migration/reset does not persist exchange secrets;
- starting a share enables only local web service, not persistent raw upload;
- receiver restart keeps the in-memory session/provider and refreshes URL;
- file dialog validation rejects missing/oversized entries;
- single-file publish still includes no selected/shared files.

---

## 17. Manual acceptance matrix

Archive the result summary under `artifacts/p9-file-exchange-evidence/` (gitignored), and record the
durable result in the Week 4/5 docs.

1. Same Windows machine, browser loopback: list and download a small text file.
2. iPhone Safari on the same private Wi-Fi:
   - enter base URL + join code;
   - download a Unicode-named photo;
   - download a video large enough to exercise streaming/range;
   - upload a photo through the same exchange page.
3. iPhone Shortcut:
   - raw `PUT /upload` remains compatible when its persistent toggle is on;
   - disabled toggle still returns the existing explanatory failure.
4. Second Windows machine:
   - download two shared files;
   - verify no repository/.secrets/config files are visible.
5. Concurrency: two devices download while one uploads.
6. Lifecycle: stop session, retry old URL, replace session, retry old URL, wait for expiry.
7. Mutation: rename/delete/change a selected file and confirm `410` rather than different content.
8. Network: toggle Wi-Fi/reconnect and confirm URL refresh/recovery behavior is understandable.

Record device/OS/browser, network profile, file sizes, duration, result, log path and any warning/error
events. Never archive the actual token/code or private user files as evidence.

---

## 18. Execution order and commit-sized units

Follow the week plans, and inside each week keep units small:

1. pure model/parser + tests;
2. response streaming seam + existing-response regression;
3. download provider + byte-equal integration;
4. token routes and safe logging;
5. Windows coordinator/UI;
6. token-protected upload reuse;
7. join code/manual entry;
8. real-device evidence;
9. release verification/docs.

After each unit:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

Before a week is complete:

```cmd
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore
cmd /c git diff --check
```

Before P9 is complete:

```cmd
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
```

Add a dedicated `scripts/p9-file-exchange-smoke.ps1` + `.cmd` no later than Week 4.

---

## 19. Stop-and-escalate conditions for a weaker implementation model

Stop the current slice and report the exact conflict instead of improvising if any of these occurs:

- implementation appears to require buffering the whole download;
- a third-party package/CDN/external QR service seems necessary;
- the proposed change would break or remove raw `PUT /upload` compatibility;
- selected paths/tokens would need to be persisted;
- an API would accept a caller-supplied filesystem path;
- completing the slice requires enabling default IPv6/Public firewall scope/cloud access;
- HTTP response streaming cannot be added without a broad rewrite of the receive parser;
- a real device disagrees with documented Range or Content-Disposition behavior;
- a security test can distinguish valid-session metadata without the token;
- unrelated user changes overlap a file and cannot be preserved.

Do not mark a week or roadmap checkbox complete merely because code compiles. Update its completion
record only after the specified tests/evidence pass.
