# P9 Week 1 Plan — Domain and Security Foundation

Status: **implemented and verified on 2026-08-21; P9-W2 remains planned**.

## Outcome

P9-W1 establishes the bounded, testable vocabulary used by every later file-exchange slice. At the
end of the week, Core has host-neutral exchange contracts, exact secret/code/route validation,
join-attempt rate limiting, and safe HTTP route logging. No production file is downloadable yet and
no new exchange route needs to be reachable from the LAN.

This order is intentional: `/x/{token}/...` is a bearer-secret URL. The current `HttpServer` logs
`request.Path` before routing, so exposing the route before sanitization would leak the credential
to JSONL and diagnostics exports.

## Scope

Implement only the following foundation:

- Core contracts for snapshots, shared-file metadata, provider lookups, open results, and read
  leases.
- Generation and strict validation of direct session tokens, opaque file ids, session ids, and
  manual join codes.
- Join-code normalization and fixed-time comparison.
- A bounded per-IP plus global join-attempt rate limiter.
- Exact parsing of the P9 route shapes without decoding any segment into a filesystem path.
- A route-log sanitizer that runs before every HTTP request/failure/response log event.
- `LogStages.FileExchange` plus defense-in-depth sensitive-field redaction.
- Pure negative/edge-case tests registered in the repository's hand-written test runner.

Do not implement in Week 1:

- response streaming, Range, `Content-Disposition`, or file I/O;
- a Windows file picker, coordinator, tray menu, or form;
- `/exchange/join`, `/x/{token}/`, download, or exchange-upload behavior;
- QR generation;
- persistence of any exchange session data.

## Required Reading

Read in this order before editing:

1. `IMPLEMENTATION_CONTROL.md` — current queue and document precedence.
2. `docs/design/README.md` — dependency, threat-model, Core/Windows, test, and logging rules.
3. `docs/design/p9-bidirectional-file-exchange.md`, especially sections 4–7, 10, 14–16, and 19.
4. `docs/design/implementation-guidance.md` section 1 — the existing HTTP/upload security rulings.
5. Existing implementation:
   - `src/WinAirReceiver.Core/Http/HttpRequest.cs`
   - `src/WinAirReceiver.Core/Http/HttpServer.cs`
   - `src/WinAirReceiver.Core/Diagnostics/LogStages.cs`
   - `src/WinAirReceiver.Core/Diagnostics/SensitiveLogRedactor.cs`
   - `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`
   - `tests/WinAirReceiver.Core.Tests/Program.cs`

Do not begin from the old P6 design's proposed type signatures without checking the current source;
P6 raw and multipart upload code is already implemented.

## Technical Stack and Constraints

| Concern | Required choice |
|---|---|
| Runtime | C# / .NET 10 BCL |
| Randomness | `System.Security.Cryptography.RandomNumberGenerator` |
| Secret comparison | `CryptographicOperations.FixedTimeEquals` over equal-length ASCII bytes |
| Encoding | Base64url without `=` for tokens/ids; Crockford Base32 subset for join code |
| Time | Explicit `DateTimeOffset now` parameter or a narrow injected clock; no sleeping tests |
| Core boundary | No WinForms, filesystem paths, `%APPDATA%`, registry, COM, or Windows-only types |
| State | In-memory only; no settings/JSON serialization of active sessions |
| Dependencies | No NuGet package and no copied third-party implementation |
| Test style | Methods in Core test project, explicitly registered in `Program.cs` |

Every new `.cs` file starts with:

```csharp
// SPDX-License-Identifier: GPL-3.0-or-later
```

Build warnings are errors. Match the existing file-scoped namespace `WinAirReceiver.Http` for Core
HTTP types.

## Fixed Technical Targets

Put these in named constants owned by one production type; do not duplicate magic values in the
server, Windows form, and tests.

| Value | Rule |
|---|---|
| Direct token | 24 random bytes → 32 base64url ASCII characters |
| Public file id | 12 random bytes → 16 base64url ASCII characters |
| Join code | 50 random bits → 10 Crockford Base32 characters |
| Join alphabet | `0123456789ABCDEFGHJKMNPQRSTVWXYZ`; reject `I`, `L`, `O`, `U` |
| Display grouping | `ABCDE-FGHIJ`; stored/compared form has no separator |
| Session lifetime | 60 minutes by default; later settings range 5–480 minutes |
| Selected files | 0–100; zero means receive-only temporary exchange |
| Outbound file ceiling | 64 GiB per selected file |
| Downloads | Maximum four active read leases process-wide |
| Join rate | Five attempts per remote IP per minute; 50 globally per minute |
| Join body | Later HTTP endpoint is capped at 1 KiB before form parsing |

The route/token/id comparisons are ordinal and case-sensitive. Join codes alone are
case-insensitive after normalization.

## Domain Contract

The canonical contract is in the P9 design section 5.3. Keep the public surface narrow. A useful
file layout is:

```text
src/WinAirReceiver.Core/Http/
  IFileExchangeProvider.cs
  FileExchangeSecrets.cs
  FileExchangeRouteParser.cs
  JoinCodeRateLimiter.cs
  HttpRouteLogSanitizer.cs
```

Names may be consolidated when that better matches the surrounding style, but do not scatter one
concept across unrelated existing files.

### Required provider semantics

`IFileExchangeProvider` is defined in Core and implemented by the Windows coordinator in Week 3.
It must support:

- token-authorized immutable snapshot lookup;
- opening a selected file by opaque `fileId`;
- join-code redemption;
- ordinary result values for `NotFound`, `Expired`, `Changed`, `TooManyDownloads`, and
  `Unavailable`, rather than exceptions for expected conditions.

`FileExchangeSnapshot` contains only session id, expiry, `AllowUploads`, and safe public file
metadata. `SharedFileSnapshot` contains only opaque id, display name, length, and captured
last-write time. Neither type may contain a path.

`SharedFileReadLease` must:

- own a readable stream and exact registered metadata;
- expose no local path;
- be `IAsyncDisposable`;
- release the active-download count exactly once even when disposal is repeated or streaming fails.

Do not add a remotely callable method that accepts a drive, path, URI, UNC name, or filename as
authority. The future URL filename is presentation only; the opaque file id is authority.

### Result types

Prefer explicit enum/record unions over `null` plus exception-message inspection. Keep enough
distinction for the server to map internal outcomes while deliberately collapsing invalid, expired,
stopped, and replaced credentials to the same external `404`.

Recommended internal outcomes:

```text
Open: Success | NotFound | Expired | Changed | TooManyDownloads | Unavailable
Join: Success | Rejected | RateLimited
Snapshot: Success | NotFound
```

Do not return the token in a loggable `ToString()` representation. Records that contain a secret
should either be private/internal state or override presentation so debugger convenience cannot
become production logging.

## Secret Generation and Validation

Separate random-byte generation from pure encoding so deterministic byte vectors can be tested
without substituting a weak production RNG.

Required behavior:

1. Use `RandomNumberGenerator.Fill` or `GetBytes`; never `Random`, GUID text, timestamps, hashes of
   paths, counters, or machine identifiers.
2. Encode base64url by converting `+` → `-`, `/` → `_`, then removing padding.
3. Validate length before scanning the alphabet. Accepted token/id characters are only
   `A-Z`, `a-z`, `0-9`, `-`, `_`.
4. Generate independent ids for every selected file. A file id is not derived from its name, path,
   length, or list index.
5. Generate 50 random join-code bits and encode exactly ten symbols. Do not introduce modulo bias
   by mapping arbitrary random bytes with `% 32` unless each symbol is sourced from a complete
   five-bit group.
6. Normalize join input by removing ASCII space and `-`, then applying invariant uppercase.
   Reject all other whitespace, non-ASCII text, ambiguous letters, wrong length, or extra data.
7. Convert two valid normalized codes to fixed-length ASCII buffers and use
   `CryptographicOperations.FixedTimeEquals`. Reject malformed input before comparison, but never
   compare valid prefixes with ordinary early-exit string equality.

Probabilistic “generate 10,000 tokens and assert unique” tests are not sufficient and can be flaky.
Test fixed-byte encoding vectors, exact alphabet/length, and the fact that the production entry
point invokes a cryptographic RNG. A small non-asserting uniqueness sanity loop may supplement,
not replace, deterministic tests.

## Join-Code Rate Limiter

The limiter runs before comparison and counts successful and failed attempts. Its public operation
should be shaped like `TryConsume(string? remoteIp, DateTimeOffset now)` so tests control time.

Implementation requirements:

- Enforce both limits; passing one does not bypass the other.
- Treat a missing/unparseable remote address as one shared `unknown` bucket.
- Normalize IPv4/IPv6 textual forms through `IPAddress.TryParse` when possible; never use the raw
  header text as an unbounded dictionary key. The socket endpoint, not `X-Forwarded-For`, is source
  identity.
- Bound tracked address buckets (recommended hard cap: 1,024). Prune expired buckets before adding
  a new one; if still full, reject rather than grow memory.
- Use a clear one-minute fixed or sliding-window algorithm. Document which one and test the exact
  boundary at `59.999s` and `60.000s`.
- Keep the lock short; do not compare codes, render pages, log, or perform I/O while holding it.
- Never log the attempted code or include it in a rejection reason.

The HTTP connection cap is already 16, but it is not a substitute for a join limiter: a client can
make many sequential connections.

## Route Parsing and Safe Logging

Recognize only these future shapes:

```text
POST /exchange/join
GET  /x/{token}/
GET  /x/{token}/files/{fileId}/{presentationName}
HEAD /x/{token}/files/{fileId}/{presentationName}
POST /x/{token}/upload
```

Parsing rules:

- Split on literal `/`; reject missing/extra authority segments and invalid token/id length before
  provider lookup.
- Never URL-decode token or file-id segments.
- The presentation name may be percent-decoded only for canonical-URL comparison; it never selects
  a local file.
- Reject `.`/`..`, encoded slashes/backslashes, NUL/control characters, and malformed percent
  escapes without passing them as paths.
- Method checks remain separate from credential checks so exact `Allow` headers can be produced
  later without creating a second parser.

`HttpRouteLogSanitizer` is a pre-routing privacy boundary. Wire it into all three current events:

- `http_request`
- `http_request_failed`
- `http_response`

Any path beginning with `/x/` must be reduced to a safe template even when malformed. A conservative
sanitizer is preferable to a clever parser that returns the raw path on errors. Expected templates:

```text
/x/{token}
/x/{token}/files/{fileId}
/x/{token}/upload
/exchange/join
```

Never log `request.Target`, query values, redirect `Location`, form bodies, or exception messages
that embed the raw secret path. Add `token`, `joinCode`, `shareUrl`, `filePath`, `fullPath`, and
equivalent field-name coverage to `SensitiveLogRedactor` as defense in depth; field-name redaction
does not replace route sanitization.

## Expected Files

Expected production changes:

- add the Core contract/helper files listed above;
- modify `src/WinAirReceiver.Core/Http/HttpServer.cs` only enough to sanitize existing log fields;
- modify `src/WinAirReceiver.Core/Diagnostics/LogStages.cs`;
- modify `src/WinAirReceiver.Core/Diagnostics/SensitiveLogRedactor.cs` only when tests prove a new
  field name needs coverage.

Expected test changes:

- add `tests/WinAirReceiver.Core.Tests/FileExchangeSmokeTests.cs`;
- extend `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs` only for server-log integration cases;
- register each test explicitly in `tests/WinAirReceiver.Core.Tests/Program.cs`.

Do not create a new test project or test-framework dependency.

## Atomic Implementation Sequence

Complete and verify one unit before starting the next:

1. **Baseline**
   - Run Core tests and record whether the untouched baseline passes.
   - Inspect overlapping user changes; do not rewrite `HttpServer.cs` wholesale.
2. **Contracts only**
   - Add snapshots, result enums/records, provider, and lease ownership contract.
   - Build before adding behavior so nullable/accessibility problems stay local.
3. **Base64url secrets**
   - Add pure encode/validate functions and deterministic vectors.
   - Add exact-length/alphabet hostile cases.
4. **Join code**
   - Add five-bit encoding, display grouping, input normalization, and fixed-time comparison.
   - Test lower case, separator placement, ambiguous letters, Unicode whitespace, short/long input.
5. **Rate limiter**
   - Add fake-time tests for per-IP, global, rollover, unknown address, pruning, and bucket cap.
6. **Route parser**
   - Add a table of valid and hostile routes. Assert no output type contains a local path.
7. **Log sanitizer first**
   - Sanitize existing request/failure/response event paths before enabling any P9 routes.
   - Feed a known token, id, code, Unicode filename, and encoded traversal into the logger and assert
     none of the secrets appear in formatted JSONL.
8. **Regression**
   - Run all Core tests and solution build.
   - Confirm P6 `/`, `/api/status`, `/api/artwork`, and `/upload` behavior is unchanged.

Keep each unit independently compilable. Do not combine this week with the Week 2 response-body
refactor.

## Automated Coverage

The canonical ids are in `docs/p9-test-matrix.md`. Week 1 must cover at least:

- deterministic token/id encoding and validation;
- join-code generation, grouping, normalization, invalid alphabet, and fixed-time comparison path;
- limiter per-address/global boundaries, rollover, pruning, and bounded key count;
- valid route classification and hostile segment rejection;
- malformed `/x/` paths sanitized without leaking their tail;
- secret field redaction in nested dictionaries/JSONL;
- existing P6 HTTP request logging still reports non-secret static paths usefully.

Tests must report granular names in `Program.cs`; one giant test returning a combined boolean is not
acceptable.

## Validation Commands

After each atomic unit:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

At Week 1 completion:

```cmd
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\p9w1-build\
cmd /c git diff --check
```

Do not run publish/release packaging for every parser edit; it becomes mandatory again in Week 5.

## Completion Gate

P9-W1 is complete only when:

- all foundation types compile with zero warnings;
- all listed positive and negative tests pass;
- no known token/code/path appears in JSONL output or diagnostics-redaction tests;
- existing Core HTTP tests pass unchanged;
- no exchange route is accidentally exposed without its later authorization behavior;
- no third-party dependency, Windows reference in Core, or persisted secret was introduced.

Do not check the roadmap item if only the type skeletons compile.

## Completion Record

Fill this section when implementation and verification actually finish; do not pre-fill it from the
plan.

```text
Implemented on: 2026-08-21
Changed:
- `src/WinAirReceiver.Core/Http/IFileExchangeProvider.cs`: retained the existing host-neutral
  snapshot, result, join-redemption, and exactly-once async read-lease contract while completing
  its missing secret-validation dependency.
- `src/WinAirReceiver.Core/Http/FileExchangeSecrets.cs`: added CSPRNG-backed token, file-id,
  session-id, and 50-bit Crockford join-code generation, encoding, normalization, validation, and
  fixed-time comparison.
- `src/WinAirReceiver.Core/Http/JoinCodeRateLimiter.cs`: added bounded fixed-window per-address and
  global attempt limiting with unknown-address bucketing and stale-bucket pruning.
- `src/WinAirReceiver.Core/Http/FileExchangeRouteParser.cs`: added exact future-route parsing with
  opaque token/id validation and hostile presentation-segment rejection.
- `src/WinAirReceiver.Core/Http/HttpRouteLogSanitizer.cs`: added pre-routing `/x/` and join-route
  templates that never retain secret path segments.
- `src/WinAirReceiver.Core/Http/HttpServer.cs`: uses the sanitized route for request, failure, and
  response log fields.
- `src/WinAirReceiver.Core/Diagnostics/LogStages.cs` and
  `src/WinAirReceiver.Core/Diagnostics/SensitiveLogRedactor.cs`: added the file-exchange stage and
  recursive sensitive-field coverage.
- `tests/WinAirReceiver.Core.Tests/FileExchangeSmokeTests.cs`,
  `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`, and
  `tests/WinAirReceiver.Core.Tests/Program.cs`: added and registered granular W1 positive/hostile
  tests, including HTTP route-log integration.

Automated evidence:
- `cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj`: PASS
- `cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\p9w1-build\`: PASS, 0 warnings, 0 errors
- `cmd /c git diff --check`: PASS
- Tests added: P9-SEC-001..009, P9-ROUTE-001..005, P9-ROUTE-007..008,
  P9-ROUTE-011, and P9-JOIN-001..006, plus lease/contract and HTTP log integration coverage.

Security review:
- Known token/code/path fixture absent from logs: PASS
- New persisted secret fields: NONE
- New dependencies: NONE

Not done / residual risk:
- W2 response streaming, Range, file I/O, exchange HTTP behavior, Windows UI, persistence, and
  real-device evidence remain intentionally unimplemented.
- The matrix row requiring a runtime `http_request_failed` event for an enabled `/x/` route remains
  open because W1 deliberately does not expose exchange route behavior; the production failure log
  field is wired to the same sanitizer.
```

## Current Boundary After Week 1

The repository has safe credentials, contracts, parsers, limits, and logs, but it still does not
serve a shared file. The next allowed slice is
[P9 Week 2 — Streaming HTTP download](p9-week2-plan.md). Do not jump directly to the WinForms page
or token upload before the streaming response path is byte-equal and bounded.

Stop and report the conflict if the work seems to require logging raw paths, accepting caller paths,
persisting secrets, adding a package, or broadly rewriting the P6 request-body parser.
