# P9 Week 2 Plan — Streaming HTTP Download

Status: **implemented and verified on 2026-08-21; direct client-abort and wall-clock stall evidence remain open**.

## Outcome

P9-W2 adds the smallest safe outbound-transfer slice to the existing hand-written HTTP server. A
token-authorized fake/in-memory provider used by Core integration tests can list and stream a file;
`GET`, `HEAD`, and exactly one byte range are correct; response memory is bounded independently of
file length; cancellation and slow clients release every lease.

This week proves the protocol and streaming seam before Windows file selection and UI are attached.
The P6 upload request-body path must keep working throughout.

## Scope

Required:

- Pure single-range parser for prefix, open-ended, and suffix byte ranges.
- Safe `Content-Disposition` formatter with ASCII fallback and UTF-8 `filename*`.
- General response-header CR/LF validation.
- Narrow streaming response-body support in `HttpResponse` / `HttpServer`.
- Token/file-id download routing through `IFileExchangeProvider`.
- Minimal token-authorized exchange-page rendering from a safe snapshot.
- Full-file `GET`, metadata-equivalent `HEAD`, and one-range `206` behavior.
- Bounded copy buffer, exact-length copy, per-write idle timeout, and deterministic disposal.
- Complete HTTP integration coverage using a fake provider and loopback TCP.

Not in Week 2:

- real Windows paths or `OpenFileDialog`;
- tray menu/form, copy URL, network-change UI, or QR;
- join-code POST behavior;
- token-protected upload;
- multiple ranges, inline playback, ZIP, folder listing, WebDAV, TLS, or IPv6-default changes.

## Required Reading

1. `docs/p9-week1-plan.md` completion record and the actual W1 diff.
2. `docs/design/p9-bidirectional-file-exchange.md` sections 7–9, 14–16, and 19.
3. Current HTTP implementation:
   - `src/WinAirReceiver.Core/Http/HttpResponse.cs`
   - `src/WinAirReceiver.Core/Http/HttpServer.cs`
   - `src/WinAirReceiver.Core/Http/HttpBodyStream.cs`
   - `src/WinAirReceiver.Core/Http/LocalWebPageRenderer.cs`
4. Current HTTP tests and fake socket patterns in
   `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`.
5. `docs/design/p6-files-and-diagnostics.md` P6.1 so response changes do not regress raw or multipart
   upload.

If W1 did not make every `/x/...` log path secret-safe, stop here and finish W1 first.

## Technical Stack and Protocol Targets

| Concern | Required implementation |
|---|---|
| Server | Existing `TcpListener` / one request per connection |
| Buffered bodies | Preserve existing `Text`, `Html`, `Json`, `Bytes`, and `Empty` helpers |
| Stream body | One owned async-disposable body with declared `long Length` |
| Copy buffer | 128 KiB, fixed or `ArrayPool<byte>`; never sized from file length |
| Write timeout | 30 seconds of no successful progress; reset after progress |
| File offset/length | Signed `long`, checked arithmetic, invariant parsing |
| Content type | Default `application/octet-stream` |
| Range | One `bytes` range only; no multipart ranges |
| Cache/privacy | `no-store`, `no-referrer`, `nosniff`, frame denial, strict CSP |
| Connection model | `Connection: close`; do not add keep-alive in P9 |

The server remains plain HTTP on the private LAN. Do not add `HttpListener`, Kestrel, ASP.NET Core,
TLS certificate generation, a MIME package, or a web framework.

## Expected Files

Likely production changes:

```text
src/WinAirReceiver.Core/Http/
  HttpResponse.cs                       (modify)
  HttpServer.cs                         (modify)
  IHttpResponseBody.cs                  (new, may be internal)
  FileSliceResponseBody.cs              (new)
  HttpByteRangeParser.cs                (new)
  ContentDispositionFormatter.cs        (new)
  FileExchangePageRenderer.cs           (new)
```

If the Week 1 contract file already owns a small related result type, extend it rather than create a
duplicate. Keep range/header formatting pure and independent of file I/O.

Expected test changes:

- extend `tests/WinAirReceiver.Core.Tests/FileExchangeSmokeTests.cs`;
- extend `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs` for loopback server integration;
- register granular cases in `tests/WinAirReceiver.Core.Tests/Program.cs`.

Do not put production fake streams/providers under `src/`; test doubles remain in the test project.

## Response Model Evolution

The current `HttpResponse` record always owns a `byte[] Body`, and `WriteResponseAsync` derives
`Content-Length` from that array. Do not replace all helpers with streams and do not load a shared
file into `Body`.

Use the narrow seam defined in the P9 design:

```csharp
internal interface IHttpResponseBody : IAsyncDisposable
{
    long Length { get; }

    ValueTask WriteToAsync(Stream destination, CancellationToken cancellationToken);
}
```

The evolved response needs these semantics even if names differ:

- buffered body remains available for all existing call sites;
- optional owned streaming body;
- explicit `ContentLength` as `long`;
- `SuppressBody` for `HEAD` while retaining GET's `Content-Length`;
- writer-owned `Content-Length`: validate it is non-negative and overwrite/ignore any caller header
  with the body/slice length so two conflicting values cannot be emitted;
- one stream factory that takes ownership of a successful `SharedFileReadLease`;
- exactly-once async disposal from `HandleClientAsync`, including header-write failure,
  cancellation, body failure, and logging failure.

Recommended control flow:

```text
read request
  -> sanitize route for logs
  -> create response (may own lease/body)
  -> write validated headers
  -> write body unless SuppressBody
  -> dispose response/body/lease in finally
  -> write safe completion/failure event
```

Do not dispose the lease when constructing the response. Do not leave disposal to GC. `HEAD` still
disposes its acquired lease even though its body writer is suppressed.

Wrap the header/body write at the per-client boundary. Socket/IO/cancellation or an unexpected body
failure gets one sanitized `http_response_write_failed`-class event and connection close; never try
to send a second HTTP error after bytes may have left the socket. The current accept loop starts
per-client work without awaiting it, so the wrapper must observe every exception and still release
the client semaphore slot—no faulted fire-and-forget task may escape.

### Preserve existing behavior

Before changing the response type, add/confirm regression tests for:

- empty response writes `Content-Length: 0`;
- buffered binary response is byte-equal;
- current status/artwork/upload responses retain status, headers, and body;
- one response is written and the connection closes;
- no caller has to understand the new streaming abstraction.

Avoid a broad record-to-class rewrite if an additive record shape can preserve call sites. If a
class is necessary for ownership/disposal, keep construction behind the existing factories and
search all `new HttpResponse` usages first.

## Byte Range Parser

Implement a pure result-returning parser before opening a provider lease. It receives the raw
`Range` header and registered file length and returns one of:

```text
None                              -> full 200
Satisfiable(start, length, end)   -> 206
Unsatisfiable                     -> 416
Malformed                         -> 416
```

Rules:

- Accept exactly `bytes=<spec>` with optional surrounding ASCII OWS only where deliberately
  supported; do not culture-parse.
- Accept `0-99`, `100-`, and `-500` forms.
- Reject empty spec, negative signs in numeric fields, plus signs, decimal points, overflow,
  multiple `Range` header values, and any comma.
- Use `long.TryParse(..., NumberStyles.None, CultureInfo.InvariantCulture, ...)` and checked
  calculations.
- Clamp an explicit end beyond EOF to `length - 1`.
- A suffix larger than the file resolves to the complete file.
- `start >= length`, `end < start`, and suffix length zero are unsatisfiable.
- For a zero-length file, ignore Range and return a normal zero-length `200`/`HEAD` as fixed by the
  master design.
- Do not implement `If-Range`, multiple ranges, or `multipart/byteranges`.

Use the snapshot's registered length to reject malformed/unsatisfiable ranges before
`OpenReadAsync`. The provider rechecks metadata when a valid transfer opens; if it reports changed,
the server maps that to `410`.

## Content-Disposition and Header Safety

Every download is an attachment. Produce both forms:

```text
Content-Disposition: attachment; filename="safe-ascii.txt"; filename*=UTF-8''percent-encoded
```

Formatter requirements:

- Take only the provider's display name, never the URL segment or a path.
- Reject or remove CR, LF, NUL, and other ASCII controls before formatting.
- Replace unsupported ASCII-fallback characters deterministically; use `download` when nothing
  remains.
- Escape `"` and `\` correctly inside the quoted fallback or replace them with `_`.
- Keep a reasonable header-length cap consistent with the filename sanitizer.
- Encode UTF-8 bytes per RFC 5987 attr-char rules; spaces become `%20`, never `+`.
- Do not use culture-sensitive casing or URL-decode/re-encode attacker input.

Add one last defense in `WriteResponseAsync`: reject a response header name/value containing CR or
LF before writing any header bytes. Also reject invalid header names. No response should be able to
inject a second header even if a future formatter regresses.

Minimum test names cover ASCII, Chinese, emoji, quotes, slash/backslash, trailing dot/space, empty,
and CR/LF input.

## Download Route Behavior

The Core server may receive an optional `IFileExchangeProvider`. Existing constructors/tests should
remain source-compatible where practical by using an optional/no-op provider.

### `GET /x/{token}/`

- Validate token format before provider lookup.
- Request a safe snapshot for `now`.
- Invalid/expired/stopped/replaced → generic `404`.
- Render only display name, formatted size, download link, expiry, and later upload affordance.
- HTML-encode all text and URI-escape each path segment.
- Never render local paths, token in visible diagnostics, session id, IPs of clients, or hidden
  configuration.
- Add CSP with no external scripts/styles, `Cache-Control: no-store`, `Referrer-Policy: no-referrer`,
  `X-Content-Type-Options: nosniff`, and `X-Frame-Options: DENY`.
- Use the no-JavaScript baseline CSP from the master design exactly; do not inherit the current P6
  page's permissive inline-script directive merely because both pages share a listener.

A minimal server-rendered page is enough in W2. Final bidirectional controls/polish land in W4.

### `GET|HEAD /x/{token}/files/{fileId}/{name}`

Order operations exactly:

1. Parse route and validate token/file-id alphabet and length.
2. Lookup safe snapshot; locate file metadata by ordinal file id.
3. Validate method and cardinality of the `Range` header.
4. Parse range against registered length; return `416` without opening a file if invalid.
5. Call `OpenReadAsync(token, fileId, now, cancellationToken)`.
6. Map provider outcome without revealing paths/details.
7. Build headers from the successful lease's verified metadata.
8. For `HEAD`, suppress body and dispose lease after headers.
9. For `GET`, stream exactly the chosen number of bytes.

The trailing `{name}` does not participate in provider lookup. Serving with the canonical
attachment header is acceptable; a canonical redirect is optional and should be deferred if it
complicates logging.

Status mapping:

| Condition | Response |
|---|---|
| Full file | `200 OK` |
| Valid single range | `206 Partial Content` |
| Invalid token/file id | `404 Not Found` |
| Changed/deleted selected file | `410 Gone` |
| Four leases already active | `429 Too Many Requests`, `Retry-After: 2` |
| Malformed/multiple/unsatisfiable range | `416 Range Not Satisfiable`, `Content-Range: bytes */<length>` |
| Unsupported method | `405 Method Not Allowed` with exact `Allow: GET, HEAD` |
| Provider I/O unavailable | non-revealing `503 Service Unavailable` |

Required file headers:

- exact `Content-Length` for full/range response;
- `Content-Type: application/octet-stream`;
- safe `Content-Disposition` with `filename` and `filename*`;
- `Accept-Ranges: bytes`;
- RFC 1123 `Last-Modified` from verified metadata;
- `Content-Range: bytes <start>-<end>/<fullLength>` for `206`;
- the common privacy/security headers above.

`HEAD` headers must match the corresponding GET variant except that it carries no body. Test both
full and ranged HEAD if Range is honored for HEAD; document and consistently test the chosen
behavior. Recommended: honor one Range for HEAD exactly as GET.

## Streaming Body Algorithm

`FileSliceResponseBody` owns the lease. On write:

1. Validate `start`, requested count, stream capability, and checked `start + count` before output.
2. Seek exactly once to `start`; for a non-seekable fake/provider stream, require it to already be
   positioned and make that contract explicit. Windows file streams in W3 are seekable.
3. Rent/allocate one buffer with at least 128 KiB usable capacity.
4. Loop while `remaining > 0`, requesting `min(128 KiB, remaining)` even if `ArrayPool` returned a
   larger array.
5. A read of zero before `remaining == 0` is early EOF and therefore a failed transfer.
6. Write only bytes actually read; decrement with checked `long` arithmetic.
7. Arm/reset a linked 30-second cancellation deadline around each progress-making read/write
   operation. Do not create orphaned `Task.WhenAny` writes.
8. Return the buffer and dispose the lease in all paths.

Rely on `NetworkStream.WriteAsync` backpressure. Do not queue chunks in a channel, call
`ReadAllBytes`, use `MemoryStream` proportional to file length, or create one task per chunk.

Logging is one start and one completion/failure event per transfer. Allowed: declared/served bytes,
range boolean/length, active lease count, safe result enum. Forbidden: filename, path, token, URL,
range request raw text, or chunk-level progress events.

## Deterministic Test Doubles

Use test-only components rather than multi-gigabyte files:

- `FakeFileExchangeProvider` with fixed token/id and counters for snapshot/open/dispose calls.
- `PatternReadStream` that exposes a virtual `long` length and generates deterministic bytes on
  demand without allocating that length.
- `RecordingWriteStream` that records maximum write size, byte count, optional payload prefix, and
  can stall/throw/cancel at a chosen offset.
- Lease callback/counter proving exactly-once release.

For byte-equality, use small and boundary-sized buffers (0, 1, 127 KiB, 128 KiB, 128 KiB + 1). For
bounded-memory behavior, expose a virtual length larger than `int.MaxValue`, cancel after a few
chunks, and assert no read/write request exceeds the fixed buffer and the lease releases. Do not
attempt to collect the virtual output in a byte array.

## Atomic Implementation Sequence

1. **Lock existing buffered behavior**
   - Add response-wire regression tests before changing `HttpResponse`.
2. **Range parser**
   - Land pure parser plus full edge table; no server changes yet.
3. **Header formatter/validator**
   - Land `Content-Disposition` and CR/LF tests.
4. **Streaming response seam**
   - Add optional body ownership, `ContentLength`, `SuppressBody`, writer disposal.
   - Run all existing P6 HTTP tests.
5. **Direct body tests**
   - Test exact copy, early EOF, destination failure, cancellation, timeout seam, and disposal.
6. **Snapshot/page route**
   - Add fake-provider token page with safe HTML and no-store/no-referrer headers.
7. **Full GET and HEAD**
   - Add exact headers/body and invalid-token/file-id cases.
8. **Range integration**
   - Add prefix/open/suffix, `416`, and `HEAD` cases.
9. **Resource/concurrency behavior**
   - Four accepted leases; fifth `429`; release then retry succeeds.
   - Cancel/stall a client; listener remains usable and lease count returns to zero.
10. **Full regression**
    - Raw PUT, multipart upload, status JSON/artwork, connection cap, RTSP tests, solution build.

Do not start the Windows UI in the same change as the response refactor. If a failing test forces
request-body edits, isolate and explain the minimum overlap.

## Automated Coverage

Complete all Week 2 rows in `docs/p9-test-matrix.md`, including:

- every range grammar/boundary case;
- Unicode/control-safe attachment headers;
- response header injection rejection;
- full/range byte equality;
- full/range `HEAD` with zero body;
- exact status and `Allow`, `Content-Length`, `Content-Range`, `Retry-After` headers;
- invalid/expired/replaced token indistinguishability at HTTP level;
- virtual large stream bounded requests;
- early EOF, cancellation, stalled/failed writer, and exactly-once lease disposal;
- server still accepts a request after a prior client aborts;
- existing raw and multipart receive tests pass.

## Validation Commands

After each unit:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

At Week 2 completion:

```cmd
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\p9w2-build\
cmd /c git diff --check
```

Optional local HTTP inspection may use a repository test client or PowerShell request against a
fixed test fixture. Do not call a public service or expose a real user file during automated tests.

## Completion Gate

P9-W2 is complete only when:

- no shared-file length can cause a same-sized allocation;
- full and range downloads are byte-equal through the real `TcpListener` integration path;
- `HEAD` has correct headers and no body;
- all body/lease/buffer resources release on success and every tested failure path;
- malformed/multiple ranges never open a file;
- tokens, ids, display names, and local paths remain absent from logs;
- every pre-existing HTTP and Core test still passes;
- the solution builds with zero warnings.

## Completion Record

```text
Implemented on: 2026-08-21
Changed:
- `src/WinAirReceiver.Core/Http/IHttpResponseBody.cs` and
  `src/WinAirReceiver.Core/Http/FileSliceResponseBody.cs`: added the owned streaming body with a
  fixed 128 KiB copy buffer, exact slice bounds, per-operation 30-second progress deadlines, and
  exactly-once lease disposal.
- `src/WinAirReceiver.Core/Http/HttpResponse.cs`: preserved all buffered factories and added the
  optional owned body, long `ContentLength`, HEAD suppression, streaming factory, and async disposal.
- `src/WinAirReceiver.Core/Http/HttpByteRangeParser.cs`: added pure prefix/open/suffix single-range
  parsing with checked long bounds and zero-length handling.
- `src/WinAirReceiver.Core/Http/ContentDispositionFormatter.cs` and
  `src/WinAirReceiver.Core/Http/FileNameSanitizer.cs`: added deterministic safe attachment headers
  with ASCII fallback and RFC 5987 UTF-8 encoding.
- `src/WinAirReceiver.Core/Http/FileExchangePageRenderer.cs`: added an encoded no-JavaScript token
  page with the required privacy/security headers.
- `src/WinAirReceiver.Core/Http/FileExchangeRouteParser.cs` and
  `src/WinAirReceiver.Core/Http/HttpServer.cs`: added optional-provider page/file routing, full and
  single-range GET/HEAD responses, strict status/Allow/Retry-After/Content-Range mapping, response
  header validation, write-failure containment, and response/body disposal.
- `tests/WinAirReceiver.Core.Tests/P9Week2SmokeTests.cs` and
  `tests/WinAirReceiver.Core.Tests/Program.cs`: added and registered granular W2 parser, header,
  streaming, fake-provider, virtual-source, loopback HTTP, cap, recovery, and log tests.

Protocol evidence:
- Full GET byte-equal: PASS
- Prefix/open/suffix Range: PASS
- HEAD parity/no body: PASS
- Malformed/multiple Range rejected before open: PASS

Resource evidence:
- Maximum copy request observed: 131072 bytes
- Virtual source length tested: 2147583647 bytes
- Lease count after cancellation/failure: 0 active; each release callback ran exactly once
- Wall-clock 30-second stall timeout: implemented, but not waited out in the automated runner

Validation:
- Core tests: PASS (`cmd /c .\\.dotnet\\dotnet.exe run --project .\\tests\\WinAirReceiver.Core.Tests\\WinAirReceiver.Core.Tests.csproj`)
- Solution build: PASS, 0 warnings and 0 errors (`cmd /c .\\.dotnet\\dotnet.exe build .\\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\\p9w2-build\\`)
- git diff --check: PASS

Not done / residual risk:
- P9-STREAM-006 and P9-STREAM-007 remain unchecked: no complete automated evidence for a real
  mid-transfer TCP client abort or waiting through the full 30-second no-progress deadline.
- Windows selected-file provider/coordinator, UI, join POST, token upload, persistence, and device
  acceptance remain intentionally deferred to W3/W4/W5.
```

## Current Boundary After Week 2

Core can safely serve a fake/provider-backed file, but the Windows product has no selection UI and
must not expose arbitrary files. The next slice is
[P9 Week 3 — Windows and browser exchange UX](p9-week3-plan.md), which supplies the only production
mapping from opaque ids to user-selected paths.

Stop and escalate if response streaming appears to require whole-file buffering, multiple range
support, a web framework, a MIME package, or a rewrite of P6 request-body parsing.
