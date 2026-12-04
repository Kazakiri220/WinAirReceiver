# P9 Week 4 Plan — Bidirectional Integration and Real-Device Acceptance

Status: **automated slice implemented on 2026-08-21; real-device acceptance remains open**.

## Outcome

P9-W4 completes the user-visible two-way LAN workflow. A phone can open the base page, redeem a
short code, enter the secret exchange page, download Windows-selected files, and upload a file back
through the same temporary session. The exchange upload reuses the P6 multipart parser and storage
handler; permanent raw `PUT /upload` remains an independent opt-in. A dedicated smoke harness and
real iPhone/second-PC evidence prove the workflow.

## Automated Slice Record

Implemented in this week slice:

- strict bounded `POST /exchange/join` parsing, rate-limited redemption, generic failures, and
  secret-safe redirect logging;
- generic root join form plus no-JavaScript token page with download and optional multipart upload;
- token upload authorization through the existing multipart reader and the same receive handler;
- independent temporary/persistent upload gates and Windows host handler-gate smoke coverage;
- paired P9 smoke scripts with deterministic prepare-only fixtures and a secret-safe manifest.

The automated slice is not the Week 4 completion gate. Same-PC browser, iPhone Safari, iPhone
Shortcut, second-PC, concurrency, lifecycle, mutation, and network evidence remain unrun.

## Scope

Required:

- `POST /exchange/join` with capped form body, strict parser, rate limiting, generic failure, and
  secret-safe `303` redirect.
- Root landing page join form without file/session metadata.
- Final mobile-friendly token page listing selected downloads and optional upload form.
- `POST /x/{token}/upload` authorized by token plus ephemeral `AllowUploads`.
- Reuse of the current `MultipartFormReader` and `ReceiveFolderUploadHandler` with no parallel save
  policy.
- Correct independence matrix for temporary upload vs persistent raw/multipart `/upload`.
- Share/receive UI wording and status polish needed for real users.
- Dedicated `scripts/p9-file-exchange-smoke.ps1` and `.cmd`.
- Real-device acceptance on iPhone Safari, iPhone Shortcut, and a second Windows PC.
- Evidence summary that excludes tokens, codes, paths, filenames, and private user files.

Optional only after every required gate passes:

- locally generated QR for the direct URL;
- XHR progress enhancement while retaining a no-JavaScript form.

Not in Week 4:

- external QR APIs/CDNs;
- multi-file browser multipart ingestion beyond the existing first-file policy;
- folder upload/download, ZIP, WebDAV, background service, cloud relay, TLS, or public Internet use;
- broad visual redesign/dark-mode work unrelated to file exchange.

## Required Reading

1. W1–W3 completion records and current diffs.
2. `docs/design/p9-bidirectional-file-exchange.md` sections 7, 9–12, 14–17, and 19.
3. Existing upload implementation:
   - `src/WinAirReceiver.Core/Http/HttpServer.cs`
   - `src/WinAirReceiver.Core/Http/HttpBodyStream.cs`
   - `src/WinAirReceiver.Core/Http/MultipartFormReader.cs`
   - `src/WinAirReceiver.Core/Http/IUploadHandler.cs`
   - `src/WinAirReceiver.Windows/FileReceive/ReceiveFolderUploadHandler.cs`
4. Existing upload tests in `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`.
5. Existing P5/P7 script patterns, especially paired `.ps1`/`.cmd`, prepare-only behavior, artifact
   directory discipline, and result manifests.
6. `docs/p9-test-matrix.md` manual-device rows before designing the smoke prompts.

Do not create a second multipart reader because the existing one already implements bounded part
headers, first-file policy, staging, reservation, and atomic placement.

## Technical Targets

| Concern | Required behavior |
|---|---|
| Join request | `application/x-www-form-urlencoded`, exact `Content-Length`, maximum 1 KiB |
| Join fields | Exactly one `code`; reject duplicates and unknown fields |
| Join limits | Five/IP/minute and 50 global/minute, applied before comparison |
| Join success | `303 See Other` to `/x/{token}/`, `Cache-Control: no-store` |
| Join failure | Generic message; no valid/expired/mistyped distinction |
| Temporary upload | Valid token + unexpired active session + `AllowUploads=true` |
| Persistent upload | Existing `FileUploadEnabled` gate only |
| Upload parser/storage | Existing multipart reader + same handler/caps/staging/atomic rename |
| Browser baseline | Standard HTML form, no JavaScript required |
| Page assets | Inline/local only; strict CSP, no CDN/network asset |
| mDNS | Advertise only base `_http._tcp` service/path; never token/code/file metadata |

## Expected Files

Likely production changes:

- `src/WinAirReceiver.Core/Http/HttpServer.cs`
- `src/WinAirReceiver.Core/Http/FileExchangePageRenderer.cs`
- one small `FormUrlEncodedParser.cs` if the logic does not fit cleanly in an existing bounded parser
  file;
- `src/WinAirReceiver.Windows/ReceiverHost.cs`
- `src/WinAirReceiver.Windows/FileExchange/FileExchangeForm.cs`
- `src/WinAirReceiver.Windows/TrayApplicationContext.cs` for final menu/state wiring.

Expected tests/scripts:

- `tests/WinAirReceiver.Core.Tests/FileExchangeSmokeTests.cs`
- `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`
- `tests/WinAirReceiver.Core.Tests/Program.cs`
- `src/WinAirReceiver.Windows/WindowsSmokeCommand.cs` or focused host smoke helper;
- `scripts/p9-file-exchange-smoke.ps1`
- `scripts/p9-file-exchange-smoke.cmd`

Do not add generated HTML/JS build tooling or npm assets.

## Join Flow

### Landing page

`GET /` may show the existing status/upload content according to its settings, plus a generic
“Join a file exchange” form while the local HTTP service is running. It must not disclose whether a
session is active or reveal selected file count/names/sizes.

The form:

- posts to `/exchange/join`;
- has one text input named `code` with autocomplete/spellcheck disabled where appropriate;
- explains that both devices must be on the same trusted LAN;
- does not include token/code in HTML, script, query string, or hidden field;
- uses no-store/no-referrer/nosniff/frame-denial headers. If the same root response also renders the
  existing P6 status UI, retain only the inline-script/connect CSP allowances that UI already needs;
  do not apply the token page's no-script CSP and accidentally break status refresh, and do not
  broaden either policy.

If both P6 status and permanent upload are disabled, the join landing page still makes the base URL
useful while a temporary exchange is intended. A no-session submission returns the same generic
failure as a wrong code.

### Bounded form parser

Process in this order:

1. Require `POST`; other methods receive `405` with exact `Allow: POST`.
2. Reject unsupported `Transfer-Encoding` and missing/conflicting/malformed `Content-Length` using
   the established P6 patterns.
3. Reject length above 1,024 bytes before reading the body.
4. Require exactly one `Content-Type` compatible with
   `application/x-www-form-urlencoded` and an accepted/absent UTF-8 charset.
5. Read exactly declared bytes through `HttpBodyStream`; incomplete body is bad request.
6. Parse ASCII field separators and percent escapes with a strict bounded parser.
7. Require exactly one `code`; reject duplicate `code`, unknown keys, missing value, invalid percent
   sequences, NUL/control characters, and decoded oversized values.
8. Apply rate limiter before comparison/redemption.
9. Normalize/compare through W1 helpers.

Do not use the existing loose upload query decoder as a security-sensitive form parser if it returns
raw input after a `UriFormatException`. The join parser must fail closed.

### Response and logging

Success:

```text
HTTP/1.1 303 See Other
Location: /x/<direct-token>/
Cache-Control: no-store
Referrer-Policy: no-referrer
```

The `Location` necessarily carries the bearer secret but must never be logged. Log only sanitized
route, success boolean/safe result, and rate-limit state. Failure and rate-limit pages must not echo
the submitted code. Use `429` plus a short `Retry-After` for an exceeded limiter; keep the body
generic.

## Exchange-Authorized Upload

The current `ReceiverHost` only constructs a real receive handler when persistent
`FileUploadEnabled` is on. P9 needs the handler for a temporary bidirectional session without
opening permanent `/upload`.

Required wiring:

- When the local HTTP service runs, construct/pass the one real receive handler required by both
  routes.
- Preserve a separate `fileUploadEnabled` Boolean for the permanent `/upload` route.
- `/x/{token}/upload` first validates the token/session and `AllowUploads`, then invokes the same
  multipart method/handler.
- Starting an exchange may enable `LocalWebServiceEnabled`; it must never silently change
  `FileUploadEnabled`.
- Both paths keep the configured `MaxUploadBytes`, `MaxConcurrentUploads`, free-space reservation,
  `.incoming` staging, collision handling, first-file rule, and atomic rename.
- Receive-folder failure is surfaced without path leakage and with a Change/Open receive-folder
  action in the Windows UI.

If constructing the shared receive handler reveals a status-only startup regression, stop the slice
and report the exact receive-folder/startup failure. Do not improvise a second handler, duplicate
upload code, or silently change the confirmed host wiring without updating the master design.

### Authorization matrix

Automate every row:

| Active valid session | `AllowUploads` | Persistent `FileUploadEnabled` | `/x/{token}/upload` | `/upload` |
|---|---:|---:|---|---|
| no | n/a | off | `404` | `403` |
| no | n/a | on | `404` | existing PUT/POST accepted |
| yes | off | off | `403` | `403` |
| yes | off | on | `403` | existing PUT/POST accepted |
| yes | on | off | multipart accepted | `403` |
| yes | on | on | multipart accepted | existing PUT/POST accepted |
| expired/stopped/replaced | any | any | generic `404` | follows persistent toggle only |

Also test wrong token, malformed token, wrong method, raw PUT to token route, missing length,
oversized length, malformed multipart, extra file part, busy, insufficient storage, and client abort.

## Final Exchange Page

Use server-rendered semantic HTML and mobile viewport support. Required content:

- “Files from this PC” list with encoded display name, human-readable size, and download button;
- clear empty-list message for receive-only sessions;
- expiry/availability message without an exact internal session id;
- when `AllowUploads=true`, one standard multipart form with `<input type="file" name="file">` and
  submit button targeting `/x/{token}/upload`;
- when false, no upload form and a concise read-only explanation;
- a note that closing/stopping WinAirReceiver ends new access;
- no local path, machine config directory, logs, sender metadata, or unrelated status data.

HTML requirements:

- encode all visible text with the platform encoder;
- URI-escape token/id/name as individual path segments, never a whole concatenated path;
- no external fonts, analytics, scripts, CSS, images, or form actions;
- `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, `nosniff`, `DENY`, strict CSP;
- usable with JavaScript disabled and at common iPhone portrait widths;
- download responses stay `attachment`, not inline media players.

After a successful upload, a simple safe confirmation page with a link back to the same token page
is acceptable. Do not put stored filename in logs; if shown to the authenticated user, HTML-encode
the handler's safe basename.

## QR Decision Gate

URL + join code is the required product. QR may be implemented only when all required tests and the
no-JavaScript phone flow pass.

If implemented:

- pure in-repository encoder, no NuGet/copied implementation/online endpoint;
- encode only the current direct URL locally;
- deterministic standard vectors for byte/mask/error-correction output;
- render locally to bitmap/SVG without writing the token to a temp file;
- dispose old images on URL change/form close;
- scan round-trip on at least iPhone Camera and record success without archiving the QR image.

If a correct encoder cannot be completed quickly, leave a documented polish item. Never weaken the
core flow or use an external QR service.

## Dedicated Smoke Harness

Create paired scripts following P5/P7 style. The `.cmd` wrapper calls the PowerShell implementation
and propagates exit code.

Recommended modes:

```text
-NoRestore                 reuse restored SDK state
-PrepareOnly               build/publish and create fixture/evidence checklist; do not wait for devices
-SkipPublish               reuse a caller-supplied published directory
-PublishDir <path>         explicit published exe directory
-ArtifactsDir <path>       default artifacts\p9-file-exchange-evidence
```

Automated preparation should:

1. publish/copy the single-file Windows host according to existing release scripts;
2. create dedicated config/log/evidence directories;
3. create non-sensitive generated fixtures with known bytes and names, including ASCII, Chinese,
   zero-length, and a larger deterministic/sparse-friendly file;
4. start the host in a P9 smoke mode or print exact manual steps without exposing token in console
   logs/manifests;
5. run loopback join/list/full/range/HEAD/upload checks where automation is reliable;
6. scan JSONL/result/diagnostics text for fixture token/code/full-path/filename absence;
7. write `p9-file-exchange-smoke.txt` with safe PASS/FAIL fields;
8. cleanly stop the test host without deleting user directories.

The script may store secrets transiently in process memory for requests. Do not write them to command
history, result manifests, PowerShell transcript, environment variables inherited by unrelated
processes, or filenames.

## Real-Device Acceptance Procedure

Use `artifacts/p9-file-exchange-evidence/` (gitignored) for generated summaries/log copies. Never
copy the actual private user file, secret URL, join code, or QR into evidence.

### A. Same-PC browser baseline

- Start a session with small ASCII, Unicode-named, zero-length, and large deterministic files.
- Join/direct-open, list, full download, resume/range if browser triggers it, and upload.
- Verify downloaded hashes locally against generated fixture hashes; hashes of generated fixtures
  may be recorded, user-file hashes may not.

### B. iPhone Safari on same private Wi-Fi

- Record iPhone model class, iOS version, Safari, Windows build, network profile, and time.
- Open base URL and redeem displayed join code.
- Download a Unicode-named photo and confirm Files/Photos receives readable content as expected.
- Download a large video sufficient to exercise streaming/range; record size/duration, not name.
- Upload one photo through the same page; confirm it appears in receive folder.
- Stop session and confirm old page cannot start another operation.

### C. iPhone Shortcut regression

- With persistent upload enabled, raw `PUT /upload` still stores the selected Shortcut file.
- With persistent upload disabled, the same route returns the existing explanatory rejection.
- A temporary `AllowUploads=true` session must not alter either persistent setting/result.

### D. Second Windows PC

- Redeem code or open direct URL, download two generated fixtures, verify bytes/hash.
- Confirm only selected entries are shown; no repository, `.secrets`, config, log, or sibling files.
- Exercise `HEAD`/Range with PowerShell or browser developer tooling if practical.

### E. Concurrent/lifecycle/network pass

- Two devices download while one uploads.
- Fill/release download cap without listener failure.
- Stop, retry old URL, replace, retry old URL, and expire a short test session.
- Rename/delete/change a selected test file and receive `410`/actionable page.
- Toggle Wi-Fi/reconnect; verify form shows offline/stale then refreshed URL with the same token/code.

For every pass record result, file size, elapsed time, warning/error event counts, and safe artifact
paths. Redact before copying logs.

## Atomic Implementation Sequence

1. **Strict join form parser**
   - Pure body/content-type/field tests; no route yet.
2. **Join endpoint**
   - Method/length/type/rate/generic error/303; verify redirect secret is not logged.
3. **Landing page**
   - Generic code form, no active-session metadata.
4. **Upload handler host wiring**
   - One real handler available without changing persistent gate; run all P6 upload tests.
5. **Token upload route**
   - Authorization matrix and all failure mappings.
6. **Final page/form**
   - Safe responsive no-JS list/download/upload workflow.
7. **Windows UI polish**
   - Accurate reachable/expiry/active/upload state, actionable errors, no paths.
8. **Smoke scripts**
   - Prepare-only and automated loopback passes with secret scan.
9. **Real-device passes**
   - Same PC, iPhone Safari, Shortcut, second PC, concurrency/lifecycle/network.
10. **Optional QR**
    - Only if all above pass; otherwise defer explicitly.

## Automated Coverage

Complete all Week 4 rows in `docs/p9-test-matrix.md`, particularly:

- strict join body/content-type/field cases;
- per-IP/global limiter at the HTTP route;
- success redirect and all secret-log assertions;
- full temporary/persistent upload authorization matrix;
- existing raw PUT and multipart `/upload` regression;
- safe page HTML/headers and Unicode encoding;
- stopped/expired/replaced token cannot upload;
- upload abort leaves no `.part` file and releases reservation;
- smoke prepare-only mode is noninteractive and deterministic.

## Validation Commands

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\p9w4-build\
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore
cmd /c git diff --check
```

The full non-prepare smoke may be interactive because real devices require the maintainer. The
script must make that explicit and must not claim PASS when device steps were skipped.

## Completion Gate

P9-W4 is complete only when:

- iPhone Safari joins, downloads small/large files, and uploads through the temporary page;
- iPhone Shortcut raw PUT still works exactly according to the independent persistent toggle;
- a second Windows PC downloads only selected files;
- stop/replace/expiry/mutation/network cases have recorded results;
- temporary upload never opens permanent `/upload`;
- no token, code, direct URL, selected full path, filename, or file content appears in logs/evidence;
- automated Core tests, build, prepare-only smoke, and real-device smoke pass;
- any skipped optional QR work is clearly marked optional, not as a failed core feature.

## Completion Record

```text
Implemented on: 2026-08-21
W4 build output: artifacts/p9w4-file-exchange-smoke
Published exe directory: artifacts/p9-file-exchange-publish/win-x64 (single-file smoke artifact; not a release package)

Automated:
- Core tests: PASS
- Solution build: PASS (0 warnings, 0 errors)
- P9 prepare-only smoke: PASS (Core, solution build, publish, Windows smoke, fixture and secret scan)
- Windows --smoke from the W4 build output: PASS (`fileExchangeSmoke=True`, `fileExchangeUploadHandlerGate=True`)
- Join and Windows smoke text secret scan: PASS
- Upload authorization matrix: PASS for automated gate paths
- Existing P6 PUT/multipart regression: PASS in the Core runner and Windows smoke
- Windows temporary-handler gate: PASS

Manual devices:
- Same-PC browser: NOT_RUN
- iPhone Safari: NOT_RUN
- iPhone Shortcut PUT enabled/disabled: NOT_RUN
- Second Windows PC: NOT_RUN
- Concurrent transfer: NOT_RUN
- Stop/replace/expiry/mutation/network: NOT_RUN

Evidence:
- Safe result manifest: artifacts/p9-file-exchange-evidence/p9-file-exchange-smoke.txt
- Manifest Windows smoke field: `windowsSmoke=PASS`
- Redacted log summary: NOT_GENERATED
- Secret URL/code/file archived: NO

Optional QR:
- NOT IMPLEMENTED (deferred polish)

Not done / residual risk:
- Real-device and published-executable acceptance is still required; W4 completion gate remains open.
```

## Current Boundary After Week 4

The automated W4 integration slice is implemented, but the complete feature has no representative
real-device evidence yet. Release claims wait for security, performance, packaging, fresh-machine,
and documentation qualification in
[P9 Week 5 — Hardening and release qualification](p9-week5-plan.md).

Stop and report if a second upload parser/save policy appears necessary, the join code would enter a
query/log, the handler wiring enables permanent upload, a device requires an external web asset, or
evidence collection would retain user secrets/files.
