# P9 Bidirectional File Exchange — Test Matrix

Status: **canonical acceptance inventory; rows stay open until code and named evidence exist**.

This matrix is the source of truth for P9 verification. Week plans explain implementation order;
this file identifies what must be proven. A compile, code review, or successful adjacent test does
not implicitly pass an unchecked row.

## How to Use This Matrix

- Add automated Core tests to `tests/WinAirReceiver.Core.Tests/` and register each granular test in
  `Program.cs`.
- Put Windows-only deterministic checks in the existing Windows smoke command or a focused helper
  it invokes. Do not make the Core test project reference the Windows host.
- Put published-exe/device orchestration in `scripts/p9-file-exchange-smoke.ps1` with the paired
  `.cmd` wrapper.
- Record manual device/OS/browser/date and safe artifact path in the P9-W4/W5 completion record.
- Change `[ ]` to `[x]` only after the specified evidence passes on the implementation being
  qualified.
- When behavior deliberately changes, update the master P9 design first, then this expected result
  and the test in the same unit.

## W5 Automated Evidence — 2026-08-21

The Core runner passed the registered `P9Week5SmokeTests`: join-secret JSONL boundary,
active-session HTTP mDNS packet boundary, TCP disconnect lease recovery at four explicit body
boundaries, injected read/write progress timeout, hostile file-route isolation, and the narrow
existing-handler multipart mapping test. The Windows smoke passed its existing aggregate fields;
`fileExchangeSelectionRules`, `fileExchangeOldLeaseGeneration`, and `fileExchangeProviderRestart`
are used only for the rows whose required assertions they actually contain.

The release evidence also passed `p9-file-exchange-smoke.ps1 -PrepareOnly`, P5W1, P5W2, and the
single-file package-content audit. These commands do not prove real iPhone/second-PC behavior,
published long-run/concurrency behavior, diagnostics coverage for a join redirect, or the actual
Windows token-upload reservation/.part lifecycle; those rows remain open below.

Evidence must never contain a real token, join code, direct URL, full path, user filename, or file
contents. Tests should use unmistakable synthetic fixtures so secret scanning is reliable.

## W5 Upload Interruption Evidence — 2026-09-06

Windows smoke now exercises a staged TCP disconnect through the real token-upload route and
`ReceiveFolderUploadHandler`. It verifies no final partial file, immediate `.part` cleanup, a
byte-equal retry using the same handler and byte quota, and persistent `/upload` still disabled.
Separate raw and multipart checks cancel after bytes reach the staging file, verify cleanup, and
prove the same handler accepts another upload. All three checks passed:
`fileExchangeAbortedUploadRecovery`, `fileUploadRawCancellationCleanup`, and
`fileUploadMultipartCancellationCleanup`.

Evidence: `artifacts/p9w5-upload-cleanup-smoke/smoke-result.txt`. This closes P9-UP-011 only;
the other upload/storage/privacy and published-device rows retain their existing status.

## iPhone Feedback Evidence — 2026-09-06

An iPhone 15 Pro Max upload at 11:20:45 +08:00 was confirmed stored with matching logged/file size
of 1,576,086 bytes. This records one successful receipt only; the full Safari flow and the revised
receipt UI still require a device retest. No manual row is closed by this observation.

Core checks passed for six-digit generation, custom-code bounds, normalization and comparison.
Windows smoke passed `fileExchangeCustomJoinCode` and `fileUploadReceiptNotifications`, including
custom-code lifecycle/HTTP join and raw/multipart storage notifications without canceled-upload
notifications. Evidence: `artifacts/p9-feedback-core-tests.txt` and
`artifacts/p9-feedback-smoke/smoke-result.txt`. Idle/active form rendering is at
`artifacts/p9-feedback-ui/`. The new single-file executable also passed Windows smoke:
`artifacts/p9-device-feedback/smoke-config/smoke-result.txt`.
The following code expectations reflect the maintainer's updated
policy; the original ten-symbol encoder remains covered as a compatibility helper.

## A. Secrets, Identifiers, and Session Domain

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-SEC-001 | 1 | Pure | Encode 24 fixed bytes as direct token | Exactly 32 base64url characters, no padding |
| [x] | P9-SEC-002 | 1 | Pure | Validate direct token lengths 31/32/33 and invalid alphabet | Only exact valid 32-character token accepted |
| [x] | P9-SEC-003 | 1 | Pure | Encode 12 fixed bytes as public file id | Exactly 16 base64url characters, no padding |
| [x] | P9-SEC-004 | 1 | Pure | Validate file-id lengths/alphabet/case | Exact valid id accepted; ordinal case preserved |
| [x] | P9-SEC-005 | 1 | Pure | Generate default code; retain legacy 50-bit encoder vector | Six decimal digits by default, including leading zeros; legacy vector unchanged |
| [x] | P9-SEC-006 | 1 | Pure | Format join code for display | Normalized code shown without added grouping |
| [x] | P9-SEC-007 | 1 | Pure | Normalize lower-case code with ASCII spaces/hyphen | Uppercase 4–12-character ASCII alphanumeric code |
| [x] | P9-SEC-008 | 1 | Pure | Custom-code bounds, Unicode whitespace, controls, non-ASCII input | Accept ASCII letters/digits within bounds; reject invalid input without character remapping |
| [x] | P9-SEC-009 | 1 | Pure | Compare equal/different codes and lengths | Equal succeeds; differing value or length fails through fixed-time buffer comparison |
| [x] | P9-SEC-010 | 3 | Host smoke | Start session with zero files and uploads allowed | Valid receive-only snapshot/session |
| [x] | P9-SEC-011 | 3 | Host smoke | Start with zero files and uploads disabled | Rejected as empty exchange with actionable UI result |
| [ ] | P9-SEC-012 | 3 | Host smoke | Start then replace session | Old token/ids fail; automatic code changes or custom code is deliberately reused; new session succeeds |
| [ ] | P9-SEC-013 | 3 | Host smoke | Stop and expire session using injected time | No new snapshot/read/join/upload; same generic external not-found behavior |
| [x] | P9-SEC-014 | 3 | Host smoke | Hold old lease across replace/stop/expiry | Lease may finish/dispose; new session count never decremented/corrupted |
| [ ] | P9-SEC-015 | 3 | Host smoke | Inspect safe snapshot and bound form model | No full path, token, code, or private entry object exposed |
| [ ] | P9-SEC-016 | 3 | Host smoke | Serialize settings before/during/after session and reset | No token/code/session id/selected path/name persisted; reset stops session |

## B. Route Parsing, Authorization, and Logging

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-ROUTE-001 | 1 | Pure | Parse exact page/download/upload/join route shapes | Correct route kind and opaque values only |
| [x] | P9-ROUTE-002 | 1 | Pure | Token/id one character short/long or invalid alphabet | Rejected before provider lookup |
| [x] | P9-ROUTE-003 | 1 | Pure | Case-change otherwise-valid token/id | Does not match original credential |
| [x] | P9-ROUTE-004 | 1 | Pure | Raw/encoded `..`, slash, backslash, drive, UNC, NUL, controls | Never converted to a filesystem path or alternate id |
| [x] | P9-ROUTE-005 | 1 | Pure | Duplicate/missing/extra route segments and bad `%` escapes | Bounded rejection, no exception escaping parser |
| [x] | P9-ROUTE-006 | 2 | HTTP | Change trailing presentation filename | Same opaque file id remains authority; cannot select another file |
| [x] | P9-ROUTE-007 | 1 | Pure | Sanitize valid page/file/upload token paths | Stable `/x/{token}` templates only |
| [x] | P9-ROUTE-008 | 1 | Pure | Sanitize malformed `/x/` path with known secret tail | Entire secret tail absent even though route parsing fails |
| [x] | P9-ROUTE-009 | 1 | HTTP/log | Request, exception, and response events for `/x/...` | All three use sanitized route; raw target/path absent |
| [ ] | P9-ROUTE-010 | 4 | HTTP/log | Successful join redirect with known token/code | Token/code/`Location` absent from JSONL and diagnostics export |
| [x] | P9-ROUTE-011 | 1 | Pure/log | Nested fields named token/code/shareUrl/filePath/fullPath | Values redacted case-insensitively and recursively |
| [x] | P9-ROUTE-012 | 5 | Packet/log | Inspect `_http._tcp` advertisement during active session | No token, code, file name/count/size, or session state in mDNS |
| [x] | P9-ROUTE-013 | 2 | HTTP | Invalid, expired, stopped, replaced token | Same status/body class; no validity oracle |
| [x] | P9-ROUTE-014 | 2 | HTTP | Unsupported methods on page/file routes | `405` with exact documented `Allow`; no provider body open |

## C. Join Form and Rate Limiting

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-JOIN-001 | 1 | Pure | First five attempts from one IP inside minute | Allowed for comparison; sixth rejected |
| [x] | P9-JOIN-002 | 1 | Pure | Attempts from distinct IPs totaling 50 inside minute | Global 51st rejected even when per-IP limits pass |
| [x] | P9-JOIN-003 | 1 | Pure | Boundary at 59.999s and 60.000s | Matches documented fixed/sliding window exactly |
| [x] | P9-JOIN-004 | 1 | Pure | Missing/malformed remote address | Uses bounded shared unknown bucket |
| [x] | P9-JOIN-005 | 1 | Pure | More than maximum tracked address buckets | Stale buckets pruned; memory capped; new attempt rejected if still full |
| [x] | P9-JOIN-006 | 1 | Pure | Concurrent limiter calls | No cap bypass, negative counts, race, or exception |
| [x] | P9-JOIN-007 | 4 | HTTP | Valid POST, content type, one code | `303` to direct token page with no-store headers |
| [x] | P9-JOIN-008 | 4 | HTTP | Missing/conflicting/malformed Content-Length | Established `411`/`400` result before unsafe body processing |
| [x] | P9-JOIN-009 | 4 | HTTP | Declared join body >1 KiB | Rejected before body read/allocation |
| [x] | P9-JOIN-010 | 4 | HTTP | Wrong media type, transfer encoding, invalid charset | Bounded `400`/`415`-class rejection per implemented contract |
| [x] | P9-JOIN-011 | 4 | Pure/HTTP | Missing/duplicate code, unknown field, invalid percent escape | Fail closed; no code echoed |
| [x] | P9-JOIN-012 | 4 | HTTP | Wrong/expired/no-session code | Same generic response text; no state distinction |
| [x] | P9-JOIN-013 | 4 | HTTP | Route-level per-IP/global limit exceeded | `429`, short `Retry-After`, generic body, server remains usable |
| [x] | P9-JOIN-014 | 4 | HTML | Root landing page with/without active session | Generic join form; no active flag/file metadata/secret |

## D. Byte Range Parsing

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-RANGE-001 | 2 | Pure | No Range header | Full-file result |
| [x] | P9-RANGE-002 | 2 | Pure | `bytes=0-99` on length ≥100 | Start 0, end 99, length 100 |
| [x] | P9-RANGE-003 | 2 | Pure | `bytes=100-` | Start 100 through EOF |
| [x] | P9-RANGE-004 | 2 | Pure | `bytes=-500` on longer file | Final 500 bytes |
| [x] | P9-RANGE-005 | 2 | Pure | Suffix larger than file | Entire file as satisfiable range/full slice per contract |
| [x] | P9-RANGE-006 | 2 | Pure | Explicit end beyond EOF | End clamped to `length - 1` |
| [x] | P9-RANGE-007 | 2 | Pure | Start equal/greater than length | Unsatisfiable |
| [x] | P9-RANGE-008 | 2 | Pure | End before start and suffix zero | Unsatisfiable |
| [x] | P9-RANGE-009 | 2 | Pure | Empty fields, plus/minus misuse, decimal, alpha | Malformed, no exception |
| [x] | P9-RANGE-010 | 2 | Pure | Comma/multiple ranges or multiple header values | `416`; no multipart response |
| [x] | P9-RANGE-011 | 2 | Pure | Values near/over `long.MaxValue` | Checked rejection; no wraparound |
| [x] | P9-RANGE-012 | 2 | Pure/HTTP | Zero-length file with Range | Normal zero-length `200`/HEAD behavior |
| [x] | P9-RANGE-013 | 2 | HTTP/provider | Malformed/unsatisfiable range | `416` with `bytes */length`; provider open count remains zero |
| [x] | P9-RANGE-014 | 2 | HTTP | Valid prefix/open/suffix range | Exact `206`, body bytes, length and `Content-Range` |

## E. Headers, Rendering, and Browser Safety

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-HEAD-001 | 2 | Pure | ASCII filename | Quoted fallback + valid UTF-8 `filename*` |
| [x] | P9-HEAD-002 | 2 | Pure | Chinese and emoji filename | Safe fallback; exact percent-encoded UTF-8 form |
| [x] | P9-HEAD-003 | 2 | Pure | Quotes/backslash/slash/trailing dot-space | No malformed quoted value or path semantics |
| [x] | P9-HEAD-004 | 2 | Pure | CR/LF/NUL/control-only/empty name | No injected header; deterministic safe fallback |
| [x] | P9-HEAD-005 | 2 | HTTP | Arbitrary response header with CR/LF/name injection | Writer rejects before emitting injected header bytes |
| [x] | P9-HEAD-006 | 2 | HTTP | Full file response headers | Exact length/type/disposition/ranges/last-modified/privacy headers |
| [x] | P9-HEAD-007 | 2 | HTTP | Range response headers | Exact `206`, length, range, full length, attachment headers |
| [x] | P9-HEAD-008 | 2 | HTTP | Full and ranged HEAD | GET-equivalent headers; zero body; lease disposed |
| [x] | P9-HEAD-009 | 2 | HTML | Filename containing HTML/script-sensitive text | Encoded visible text and URI segment; no executable markup |
| [x] | P9-HEAD-010 | 4 | HTML | Exchange page with JS disabled | List/download/upload form usable without external assets |
| [x] | P9-HEAD-011 | 4 | HTTP/HTML | Page and file security headers | `no-store`, `no-referrer`, `nosniff`, `DENY`, strict CSP |
| [x] | P9-HEAD-012 | 4 | HTML | Receive-only/download-only/bidirectional snapshots | Correct affordances; no path/config/session id leakage |

## F. Streaming, Disposal, and Resource Bounds

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-STREAM-001 | 2 | Direct | Source lengths 0, 1, 127 KiB, 128 KiB, 128 KiB+1 | Exact byte count/content; bounded requests |
| [x] | P9-STREAM-002 | 2 | Direct | Nonzero range offset/length | Exactly requested slice, one correct seek |
| [x] | P9-STREAM-003 | 2 | Direct | Virtual source >`int.MaxValue`, cancel after chunks | No proportional allocation/cast; requests ≤ buffer bound |
| [x] | P9-STREAM-004 | 2 | Direct | Early EOF before declared slice length | Transfer fails safely; lease/buffer released |
| [x] | P9-STREAM-005 | 2 | Direct | Destination throws during write | Exception contained at request boundary; lease released once |
| [x] | P9-STREAM-006 | 2 | HTTP | Client disconnects after headers/first/middle/final chunk | Listener survives; active count returns to baseline |
| [x] | P9-STREAM-007 | 2 | Direct/HTTP | Read/write makes no progress past timeout | Canceled near configured deadline; no orphan write/task |
| [x] | P9-STREAM-008 | 2 | Direct | Dispose response/body/lease repeatedly | Underlying lease release callback occurs exactly once |
| [x] | P9-STREAM-009 | 2 | HTTP | Four open downloads then fifth | Four accepted, fifth `429 Retry-After: 2` |
| [x] | P9-STREAM-010 | 2 | HTTP | Release one of four then retry | New download accepted; counter accurate |
| [x] | P9-STREAM-011 | 2 | HTTP | Failure on one transfer then normal request | Subsequent page/download succeeds |
| [ ] | P9-STREAM-012 | 5 | Published | Large generated file | Byte-equal/hash-equal; server memory does not scale with file length |
| [ ] | P9-STREAM-013 | 5 | Published | Four downloads plus uploads | No deadlock/starvation/listener failure |
| [ ] | P9-STREAM-014 | 5 | Published | ≥60-minute representative workload | Stable memory/handles/tasks; safe expiry behavior |

## G. Download HTTP and File Mutation

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-DL-001 | 2 | HTTP | Valid token/id full GET from fake provider | `200`; exact bytes and headers |
| [x] | P9-DL-002 | 2 | HTTP | Unknown id under valid session | Generic `404`; no other file opened |
| [x] | P9-DL-003 | 2 | HTTP | Provider changed/deleted result | `410` with non-revealing share-again message |
| [x] | P9-DL-004 | 2 | HTTP | Provider unavailable result | Safe `503`; no path/exception details |
| [x] | P9-DL-005 | 3 | Host smoke | Open selected temp file | Lease bytes and metadata match registration |
| [x] | P9-DL-006 | 3 | Host smoke | Modify length after selection | `Changed`; no new bytes served |
| [x] | P9-DL-007 | 3 | Host smoke | Modify timestamp with same length | `Changed` |
| [x] | P9-DL-008 | 3 | Host smoke | Delete/rename then replace another file at path | `Changed`, never silently serves replacement |
| [x] | P9-DL-009 | 3 | Host smoke | Unreadable/open-conflict case | `Unavailable`; slot released; no path text |
| [ ] | P9-DL-010 | 3 | Host/manual | Select duplicate/missing/directory/>64 GiB/>100 entries | Deterministic rejection/dedup and actionable safe basename message |
| [ ] | P9-DL-011 | 3 | Host/manual | Unicode/zero-byte valid selections | Safe list and successful download |
| [ ] | P9-DL-012 | 3 | HTTP/manual | Request sibling/unselected/repository/config filename | `404`; no enumeration/metadata oracle |

## H. Upload Reuse and Gate Independence

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-UP-001 | 4 | HTTP | No session, persistent off | Token route `404`; `/upload` existing `403` |
| [x] | P9-UP-002 | 4 | HTTP | No session, persistent on | Token route `404`; raw/multipart `/upload` accepted |
| [x] | P9-UP-003 | 4 | HTTP | Session upload off, persistent off/on | Token route `403`; `/upload` follows persistent setting only |
| [x] | P9-UP-004 | 4 | HTTP | Session upload on, persistent off | Token multipart accepted; `/upload` remains `403` |
| [x] | P9-UP-005 | 4 | HTTP | Session upload on, persistent on | Both routes accepted under their own gates |
| [x] | P9-UP-006 | 4 | HTTP | Expired/stopped/replaced/wrong token | Token upload generic `404`; permanent route unaffected |
| [x] | P9-UP-007 | 4 | HTTP | Raw PUT to token route / wrong method | Rejected with exact `Allow`; no storage write |
| [x] | P9-UP-008 | 4 | HTTP | Token multipart missing/conflicting/oversized length | Same bounded P6 validation and mapping |
| [ ] | P9-UP-009 | 4 | HTTP | Malformed multipart/missing final boundary/extra file | Existing first-file/rejection policy preserved |
| [ ] | P9-UP-010 | 4 | HTTP/host | Busy, quota, insufficient storage, unavailable folder | Existing safe status mapping; reservation released |
| [x] | P9-UP-011 | 4 | HTTP/host | Client abort during staged write | No final partial file; `.part` cleanup/recovery policy works |
| [x] | P9-UP-012 | 4 | Host smoke | Start temporary exchange while persistent off | Saves only `LocalWebServiceEnabled`; `FileUploadEnabled` stays false |
| [ ] | P9-UP-013 | 4 | Regression | Existing iPhone Shortcut raw PUT enabled/disabled | Same contract/status/storage as before P9 |
| [ ] | P9-UP-014 | 4 | Log/export | Token and permanent uploads with known fixture names/paths | No token/path/name/body in JSONL/diagnostics evidence |

## I. Windows Host, UI, Network, and Persistence

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-WIN-001 | 3 | Host smoke | Coordinator created by tray and injected into host | Same provider reference in each runtime |
| [x] | P9-WIN-002 | 3 | Host smoke | Receiver stop/start or conservative restart | Session retained in process; listener receives same provider |
| [x] | P9-WIN-003 | 3 | Host smoke | Address changes with active session | Token/code unchanged; displayed URL/address refreshed |
| [ ] | P9-WIN-004 | 3 | Host/UI | No private IPv4 / listener fault | UI says unreachable with action; no false Ready claim |
| [ ] | P9-WIN-005 | 3 | Host/UI | Open File Exchange repeatedly | One modeless form focused; no duplicate event/timer ownership |
| [ ] | P9-WIN-006 | 3 | Host/UI | HTTP state events during open/close | UI-marshalled updates; no cross-thread/disposed-control exception |
| [ ] | P9-WIN-007 | 3 | UI | Inspect table, tooltip, errors, clipboard behavior | No selected-file paths; configured receive path only in its dedicated local control; URL copied only explicitly |
| [ ] | P9-WIN-008 | 3 | UI | Add/remove/clear/start/replace/stop | Controls/state/countdown/count accurate and actionable |
| [ ] | P9-WIN-009 | 3 | UI | Open receive folder / persistent Shortcut toggle | Existing behavior preserved under submenu |
| [ ] | P9-WIN-010 | 3 | Settings | Normalize optional lifetime/upload defaults and reset | Only safe preferences persist; range/default correct |
| [ ] | P9-WIN-011 | 3 | Exit/reset | Active session during application exit/reset | New access stopped; no user file deletion/history persistence |
| [ ] | P9-WIN-012 | 4 | UI/browser | Network reconnect while page open | UI clearly marks stale/offline then new reachable URL; old-IP failure understandable |

## J. Release, Regression, and Package Hygiene

| Done | ID | Week | Level | Test / stimulus | Required result |
|---|---|---:|---|---|---|
| [x] | P9-REL-001 | 1–5 | Automated | Full Core test runner | All tests pass; nonzero exit on any failure |
| [x] | P9-REL-002 | 1–5 | Build | Solution build with warnings as errors | PASS, zero warnings |
| [x] | P9-REL-003 | 4 | Script | P9 smoke `-PrepareOnly` | Deterministic noninteractive PASS and safe fixture/manifest |
| [ ] | P9-REL-004 | 4–5 | Script | Full P9 smoke | Automated + explicitly completed device steps; skipped is not PASS |
| [x] | P9-REL-005 | 5 | Script | P5W1 release verification | PASS with single-file shape |
| [x] | P9-REL-006 | 5 | Script | P5W2 isolated/fresh-machine smoke | PASS without repository-local secrets/config |
| [x] | P9-REL-007 | 5 | Package | Inspect release/stage/archive | No fixtures, received/shared files, settings/logs/evidence/tokens/codes/sidecars |
| [x] | P9-REL-008 | 5 | Regression | P6 raw/multipart/status/artwork/discovery | All existing tests/smokes PASS |
| [ ] | P9-REL-009 | 5 | Regression | P7 native smoke and P8 available automated smoke | No P9-caused regression; unavailable external P8 target noted separately |
| [ ] | P9-REL-010 | 5 | Manual | AirPlay playback during large transfer | Playback and transfer complete; warnings/underruns recorded |
| [x] | P9-REL-011 | 5 | Docs | English/Chinese README, release notes, headless/build/handoff | Match verified behavior and trusted-LAN/non-AirDrop boundaries |
| [x] | P9-REL-012 | 1–5 | Hygiene | `git diff --check` | PASS; unrelated user changes preserved |

## K. Manual Device Acceptance

These rows require real devices and the published executable for final Week 5 closure.

| Done | ID | Week | Device / action | Required result and safe evidence |
|---|---|---:|---|---|
| [ ] | P9-MAN-001 | 4 | Same-PC browser: join/list/small/zero/Unicode download | Correct list/content; browser/version/date/result recorded |
| [ ] | P9-MAN-002 | 4 | Same-PC browser: token upload | File stored in configured folder; no permanent gate change |
| [ ] | P9-MAN-003 | 4–5 | iPhone Safari: base URL + join code | Redirects to active exchange without code/token in evidence |
| [ ] | P9-MAN-004 | 4–5 | iPhone Safari: Unicode photo download | Readable downloaded content/name behavior recorded |
| [ ] | P9-MAN-005 | 4–5 | iPhone Safari: large video download | Completes/resumes as applicable; size/duration/result recorded |
| [ ] | P9-MAN-006 | 4–5 | iPhone Safari: photo upload from exchange page | Stored successfully through temporary gate |
| [ ] | P9-MAN-007 | 4–5 | iPhone Shortcut raw PUT on/off | Enabled stores; disabled rejects; temporary session does not alter it |
| [ ] | P9-MAN-008 | 4–5 | Second Windows PC: download two selected fixtures | Byte/hash equal; no unselected/sibling files visible |
| [ ] | P9-MAN-009 | 4–5 | Two download devices + one uploader | Concurrent success or exact documented cap result; listener healthy |
| [ ] | P9-MAN-010 | 4–5 | Stop, replace, expiry, retry old URL | Old URL fails; automatic code changes; deliberately reused custom code joins current session |
| [ ] | P9-MAN-011 | 4–5 | Rename/delete/change selected fixture | `410`/share-again behavior; replacement bytes never served |
| [ ] | P9-MAN-012 | 4–5 | Toggle Wi-Fi/reconnect/network address | Same credentials, refreshed URL, clear stale/offline UI |
| [ ] | P9-MAN-013 | 5 | Published exe on isolated/fresh config | Full two-way workflow works outside repository tree |
| [ ] | P9-MAN-014 | 5 | Long/large transfer and process metrics | Bounded/stable memory/handles/tasks with safe summary |
| [ ] | P9-MAN-015 | 5 | Simultaneous RAOP playback and transfer | Both complete; audio metrics/warnings safely summarized |
| [ ] | P9-MAN-016 | 4 | Optional QR, only if implemented | iPhone Camera round-trip; QR image/token not archived |

## Evidence Manifest Template

The P9 smoke script should write a safe manifest under
`artifacts/p9-file-exchange-evidence/p9-file-exchange-smoke.txt`. Recommended fields:

```text
result=PASS|FAIL|INCOMPLETE
timestampUtc=<ISO-8601>
version=<assembly version>
windowsBuild=<build>
publishedSingleFile=True|False
coreTests=True|False
loopbackJoin=True|False
loopbackFullDownload=True|False
loopbackRange=True|False
loopbackHead=True|False
loopbackTokenUpload=True|False
persistentUploadRegression=True|False
secretScan=True|False
iphoneSafari=PASS|FAIL|NOT_RUN
iphoneShortcut=PASS|FAIL|NOT_RUN
secondWindowsPc=PASS|FAIL|NOT_RUN
concurrencyLifecycle=PASS|FAIL|NOT_RUN
networkRecovery=PASS|FAIL|NOT_RUN
largeTransfer=PASS|FAIL|NOT_RUN
longRun=PASS|FAIL|NOT_RUN
raopConcurrent=PASS|FAIL|NOT_RUN
```

Never add fields containing URL, token, code, IP if policy excludes it, full path, filename, body,
clipboard contents, or user-file hash. Safe generated-fixture length/hash may live in a separate
test-only details file when needed for byte verification.

## Standard Commands

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
cmd /c git diff --check
```

The full P9 smoke and published-exe manual rows may wait for the maintainer/device window. Leave them
unchecked and label the phase incomplete until run; do not replace device evidence with a loopback
`HttpClient` pass.
