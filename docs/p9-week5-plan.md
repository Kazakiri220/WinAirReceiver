# P9 Week 5 Plan — Hardening and Release Qualification

Status: **in progress; automated release evidence is passing, while device, long-run, and several
security-boundary rows remain open**.

## Outcome

P9-W5 turns the Week 4 working feature into a release-qualified one. It closes the complete test
matrix, performs a focused security/privacy review, demonstrates bounded memory and long-transfer
stability, verifies fresh-machine single-file packaging, updates user/operator documentation, and
records durable evidence. Only after these gates pass may P9 roadmap items be checked complete.

The partially qualified P8 sender remains experimental preview work. P9 is the current release
priority; P8.3 external-target qualification resumes afterward without renumbering its history.

Current W5 state: the focused Core/loopback hardening tests, Windows host smoke, single-file
package audit, P9 prepare-only run, P5W1 release verify, P5W2 fresh-machine smoke, and P6 discovery
smoke passed on 2026-08-21. The full P9 command remains `NOT_RUN` by design because it requires named
real-device steps. No P9 completion claim is made from these automated results.

## Scope

Required:

- Full P9 test-matrix closure and gap review.
- Security review of authorization, traversal, header injection, rate limits, logging, and settings.
- Resource/performance validation for large, concurrent, stalled, canceled, and long-duration
  transfers.
- Regression of receiver playback, P6 local web/upload, P7 native integration, and P8 preview
  startup/smoke surfaces.
- Single-file publish, isolated/fresh-machine smoke, package-content audit, and diagnostics export.
- Final iPhone/second-PC release-candidate pass using the published executable.
- README/release notes/headless/troubleshooting documentation for file exchange.
- Completion records in week plans, roadmap, and a safe release evidence manifest.

Not authorized by this week:

- changing product scope to cloud/public Internet access;
- adding TLS/account systems or a Windows service;
- implementing AirPlay 2, finishing P8.3, or unrelated UI features in the same release unit;
- adding dependencies to improve benchmark/report tooling;
- silently relaxing a failed security/real-device criterion.

## Required Reading

1. All P9 week completion records and `docs/p9-test-matrix.md`.
2. `docs/design/p9-bidirectional-file-exchange.md`, especially success definition, logging,
   security checklist, acceptance, and stop conditions.
3. `docs/code-review-0.1.0.md` to reuse the repository's prior hostile-input audit mindset.
4. `docs/release-packaging.md`, `docs/release-packaging-status.md`, and P5 status docs.
5. Existing release/fresh-machine/iPhone scripts:
   - `scripts/p5w1-release-verify.ps1`
   - `scripts/p5w2-fresh-machine-smoke.ps1`
   - `scripts/p5w3-iphone-playback-regression.ps1`
   - `scripts/p9-file-exchange-smoke.ps1`
6. User documentation:
   - `README.md`
   - `README.zh-CN.md`
   - `docs/release-notes.md`
   - `docs/headless.md`
   - `docs/build.md`
   - `docs/handoff.md`

Do not mark a row passed from code inspection when its evidence column requires an automated or
real-device run.

## Technical and Release Acceptance Targets

### Functional

- Browser upload and raw Shortcut PUT receive paths work on the published executable.
- Windows-selected full/range/HEAD download works on iPhone Safari and second Windows PC.
- Join code, direct URL, receive-only session, download-only session, and bidirectional session all
  behave as documented.
- Stop, replace, expiry, file mutation/deletion, listener restart, and network-address change have
  actionable outcomes.
- Only selected files are visible/addressable; no directory or sibling-file exposure.

### Security/privacy

- No raw token, join code, redirect URL, selected full path, default receive path, filename fixture,
  or body bytes in JSONL/diagnostics/result manifests.
- Invalid/stopped/expired/replaced tokens are externally indistinguishable.
- Join rate limits hold under sequential and concurrent attempts; limiter state is bounded.
- Header/request parser hostile cases cannot inject, traverse, allocate by attacker length, or stop
  the listener.
- Session secrets and selected paths are absent from settings before/during/after reset/restart.
- mDNS packet/TXT data contains no session or file metadata.

### Resource/stability

- Server memory does not scale with shared-file length.
- Four concurrent downloads plus existing upload cap operate without deadlock/starvation.
- Fifth download is rejected promptly and succeeds after a lease releases.
- Slow/aborted clients time out/release resources and do not kill other transfers or listener.
- A large transfer completes byte-equal; a 60-minute or representative long run has no unbounded
  handle/task/memory growth.
- Process exit/restart leaves no temp response files; aborted uploads retain existing `.incoming`
  cleanup behavior.

### Distribution

- Self-contained single-file `win-x64` artifact remains the product shape.
- No selected/shared/received fixture, settings, log, `.secrets`, token, code, or loose dependency is
  included in the package.
- Fresh/isolated launch creates only expected config artifacts and can complete P9 smoke.
- Version/release notes accurately call AirPlay sender experimental and P9 file exchange supported.

## Expected Files

Week 5 is primarily verification and truthful closure, not a new feature layer. Expected changes:

- close missing cases in `tests/WinAirReceiver.Core.Tests/FileExchangeSmokeTests.cs`,
  `HttpSmokeTests.cs`, and `Program.cs`;
- extend `src/WinAirReceiver.Windows/WindowsSmokeCommand.cs` or its focused P9 helper only for a
  deterministic host-only gap;
- harden `scripts/p9-file-exchange-smoke.ps1` and `.cmd` and, where necessary, add narrow P9 checks
  to existing release scripts without duplicating their publish pipeline;
- update `README.md`, `README.zh-CN.md`, `docs/release-notes.md`, `docs/headless.md`, `docs/build.md`,
  `docs/release-packaging.md`, `docs/handoff.md`, `docs/roadmap.md`, this week's Completion Record,
  and `docs/p9-test-matrix.md`;
- change production HTTP/coordinator/UI files only to fix a specific failed matrix/security/resource
  finding, with a regression test tied to that finding.

Generated fixtures, logs, packages, screenshots, and evidence remain under `artifacts/` and are not
committed. Do not add a benchmark project/package merely to produce the Week 5 report.

## Automated Coverage

Close every applicable automated row in `docs/p9-test-matrix.md`, including the full SEC, ROUTE,
JOIN, RANGE, HEAD, STREAM, DL, UP, WIN, and REL groups. In particular, Week 5 must not leave these
classes represented only by code inspection:

- known-secret absence from raw JSONL, diagnostics export, settings, result manifests, and mDNS;
- hostile route/range/header/form inputs and checked `long` boundaries;
- exact full/range/HEAD bytes and headers through the real loopback listener;
- virtual-large-source bounded copy, early EOF, abort, timeout, exactly-once disposal, and
  post-failure listener health;
- download/upload concurrency caps and their release/retry paths;
- session stop/replace/expiry/restart and old-lease generation safety;
- the complete temporary-versus-persistent upload authorization matrix;
- single-file/isolated package contents and deterministic `-PrepareOnly` smoke behavior.

Manual iPhone/second-PC rows remain separate. An automated loopback result cannot check them.

## Focused Security Review

Review code and tests using this data-flow table. Record file/line references in the private working
notes, then summarize outcomes without secrets in the completion record.

| Input/asset | Authority boundary | Required proof |
|---|---|---|
| Request path | Token + opaque id only | Filename/path traversal cannot reach filesystem lookup |
| Join body | 1 KiB strict form + rate limiter | Duplicate/unknown/encoded hostile input fails closed |
| Range | Pure checked parser | No overflow, multi-range, oversized allocation, or invalid seek |
| Display name | Selected basename + formatter | HTML/header injection impossible |
| Selected path | Local dialog/coordinator only | Never serialized/logged/returned to Core snapshot |
| File contents | Owned read lease + bounded stream | No buffering, diagnostics, hashing by default |
| Upload body | Existing bounded P6 parser/handler | Same quota/confinement/staging; independent route gate |
| Token/code | In-memory bearer credentials | CSPRNG, expiry/replace/stop, fixed-time code compare |
| Logs/evidence | Sanitizer + redactor | Known fixtures absent from raw and exported output |
| mDNS | Public LAN multicast | Base service only, no secret/session/file state |

### Hostile cases to re-run

- encoded/raw `..`, slash, backslash, drive letter, UNC text, NUL, overlong segment, bad percent
  escape, alternate casing, duplicate slash, and extra route segment;
- token/id one character short/long, invalid alphabet, valid prefix plus suffix;
- `Range` overflow at `long.MaxValue`, negative/plus/whitespace/comma/empty fields;
- filename with Chinese/emoji/quotes/backslash/CR/LF/control-only/very long text;
- duplicate/conflicting `Content-Length`, transfer encoding, truncated body, oversized join form;
- repeated join attempts from one/many fake addresses and missing remote address;
- stop/replace race between snapshot, lease open, upload authorization, and response write;
- selected file swapped/changed between validation and open;
- client disconnect during headers, first chunk, final chunk, and upload staging;
- diagnostics export while sessions/transfers are active.

If any path from remote input reaches `Path.Combine`, `File.Open`, `FileInfo`, or a logged raw field,
the review fails until the data flow is removed or proven opaque-id-only.

## Performance and Stability Plan

No new benchmark package is needed. Use generated fixtures, fake streams, process counters, and the
existing smoke harness.

### Automated bounded-copy proof

- Virtual pattern source length greater than `int.MaxValue`.
- Copy/cancel after multiple chunks.
- Assert every requested read/write ≤ 128 KiB (or the documented pool-buffer bound).
- Assert response `ContentLength` remains `long` and no cast to `int` occurs.
- Assert lease/buffer release and server accepts a subsequent request.

### Published-exe large transfer

- Use a generated non-sensitive file large enough to outlive transient startup allocations; 4 GiB
  sparse/deterministic fixture is recommended when the filesystem supports it, otherwise record the
  largest practical size and why.
- Measure process working set/managed heap before warm transfer, during steady state, and after.
- The result must demonstrate that memory is roughly constant rather than proportional to file
  size. A practical investigation threshold is a sustained >64 MiB server working-set increase per
  single transfer after warm-up; it is a diagnostic threshold, not permission to ignore smaller
  leaks.
- Verify resulting bytes/hash for generated fixtures.
- Record throughput only as environment evidence, not a guaranteed product claim.

### Concurrency and slow clients

- Four outbound downloads simultaneously; fifth receives `429` quickly.
- Three inbound uploads use the existing cap/reservations while downloads continue.
- One deliberately stalled downloader exceeds the 30-second progress timeout; other clients remain
  healthy.
- Cancel transfers at several offsets, then inspect active lease/upload counters, open handles, task
  count trend, `.incoming`, and listener health.

### Long run

- Keep a representative large/looped transfer workload running at least 60 minutes or long enough
  to cross a normal session expiry in a shortened test configuration plus one default-lifetime
  check.
- Sample working set, handles, active transfers, warnings/errors at intervals.
- Existing leases may finish after expiry; no new lease begins.
- Do not log chunk progress; the harness may sample process metrics externally.

Record hardware/network/file-system context so future regressions can compare like with like.

## Regression Matrix

P9 shares `HttpServer`, host lifecycle, settings, mDNS, tray menus, and release packaging. Run:

- all Core tests;
- P9 smoke full pass;
- P6 browser multipart/raw PUT/status/artwork and discovery smoke;
- P7 Now Playing/SMTC smoke appropriate for the environment;
- P8 target-discovery/loopback automated smoke where available;
- P5 release verify and fresh-machine smoke;
- published-exe iPhone AirPlay playback regression if a release candidate is being declared.

File exchange must not delay/interrupt RAOP playback beyond ordinary shared network/disk load. During
one manual pass, play from iPhone while a large download and upload run; record audio warnings,
underruns, and transfer outcome. This is evidence, not a promise of unlimited hardware capacity.

## Validation Commands and Package Verification

Reuse existing scripts rather than creating a second publish pipeline. Extend verification only
where P9 adds observable requirements.

Required sequence:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
cmd /c scripts\p5w2-fresh-machine-smoke.cmd -NoRestore
cmd /c git diff --check
```

Then run the published P9 real-device pass from the isolated release directory. If P5W3 is required
for the release candidate:

```cmd
cmd /c scripts\p5w3-iphone-playback-regression.cmd -SkipPublish -PublishDir <verified-publish-dir> -ArtifactsDir artifacts\p9-iphone-playback-regression
```

Package audit checks:

- exactly expected executable/release files;
- no `.dll` sidecars that violate the current single-file contract;
- no settings/logs/evidence/fixtures/received/shared files;
- no `.secrets`, key override, token/code text, direct URLs, or receive-folder staging;
- no new third-party license/dependency inventory because P9 adds none.

Do not commit generated artifacts.

## Documentation Deliverables

Update user-facing docs only to behavior actually verified:

- `README.md` and `README.zh-CN.md`
  - what “File exchange” does;
  - same-private-LAN/trusted-network warning;
  - PC→phone and phone→PC quick start;
  - direct URL/join-code lifecycle;
  - persistent Shortcut upload distinction;
  - stop/expiry and receive-folder behavior;
  - no claim of native AirDrop/AWDL.
- `docs/release-notes.md`
  - P9 feature and known boundaries;
  - P8 external-target qualification still pending/experimental.
- `docs/headless.md`
  - document what is and is not available without WinForms selection UI; do not invent a remote path
    API for headless mode.
- `docs/build.md` / `docs/release-packaging.md`
  - P9 smoke commands and evidence location.
- `docs/handoff.md`
  - current implementation state, manual evidence, remaining risks, next queue.
- P9 week plans/test matrix/roadmap
  - fill completion records and check only proven items.

Do not publish secret URLs/screenshots or user filenames in README examples. Use obvious placeholders
such as `http://192.168.1.20:8080/x/<temporary-token>/`.

## Atomic Implementation Sequence

1. **Matrix audit**
   - Map every row to a test/script/manual evidence item; add missing negative tests.
2. **Security review**
   - Trace every input/secret/path/log boundary; fix and retest findings one at a time.
3. **Resource tests**
   - Virtual large stream, abort/timeout, concurrency, post-failure listener health.
4. **Published performance pass**
   - Large/concurrent/long run with safe metrics and byte verification.
5. **Cross-feature regression**
   - P6/P7/P8/RAOP playback surfaces.
6. **Release/fresh-machine pipeline**
   - Publish, package audit, isolated P9 smoke.
7. **Published real-device RC pass**
   - iPhone Safari/Shortcut, second PC, lifecycle/network, simultaneous playback.
8. **Documentation**
   - User docs/release notes/handoff with exact verified boundaries.
9. **Planning-state closure**
   - Fill W1–W5 records; update roadmap checkboxes and current queue only after evidence passes.

Do not combine multiple security fixes into an opaque rewrite. Preserve a reviewable reason and test
for each finding.

## Final Completion Gate

P9 is complete only when all of the following are true:

- every required automated row in `docs/p9-test-matrix.md` passes;
- every required manual-device row has dated published-exe evidence;
- security checklist has no unresolved high/medium finding;
- bounded-memory, timeout, concurrency, and long-run evidence passes;
- P6/P7/receiver regressions pass and no material P8 preview regression is introduced;
- release/fresh-machine scripts and package-content audit pass;
- English and Chinese user docs match behavior and state the trusted-LAN boundary;
- logs/evidence/package/settings contain none of the known secret/path/file fixtures;
- roadmap/completion records reflect evidence, not intention.

If a manual device or external environment is unavailable, leave the corresponding item unchecked
and report it as awaiting validation. Do not convert “not tested” to PASS.

## Upload Interruption Follow-up — 2026-09-06

- Fixed raw and multipart cancellation leaving `.incoming/*.part` files until the next startup.
  Cleanup now runs in `finally` after the file stream is closed; cancellation still propagates
  and the existing startup cleanup remains in place.
- Added Windows smoke checks for raw/multipart cancellation after staged bytes, plus a TCP abort
  through the real temporary upload route. Each verifies cleanup and a successful retry using
  the same handler, so leaked upload slots or byte reservations fail the check. The token-route
  check also verifies the persistent upload gate stays off.
- Verified: Core runner PASS; solution build PASS with zero warnings/errors; Windows smoke PASS
  (`fileUploadRawCancellationCleanup=True`, `fileUploadMultipartCancellationCleanup=True`,
  `fileExchangeAbortedUploadRecovery=True`). Evidence:
  `artifacts/p9w5-upload-cleanup-smoke/smoke-result.txt`.
- Build used command-line `TargetPlatformSdkPath` pointing to the repository's `.dotnet/packs/`
  and `TargetPlatformDisplayName=Windows` to avoid sandbox-inaccessible SDK discovery. Project
  settings and target frameworks were unchanged.
- P9-UP-011 is closed. Other W5 host/privacy, published resource, and real-device gates remain open;
  the dated completion record below is historical evidence, not final P9 qualification.

## iPhone Feedback Follow-up — 2026-09-06

- The iPhone 15 Pro Max report of upload success without an obvious received file was checked
  against local storage: an upload at 11:20:45 +08:00 was stored, with log and file size both
  1,576,086 bytes. User filename, receive path and file contents are omitted from this record.
- Added receipt callbacks only after successful storage, latest-file/folder feedback in the
  exchange window, and a tray notification. Notification failures cannot turn a stored upload
  into an HTTP failure. The phone's confirmation explains where to find the received file.
- Simplified the tray to one File exchange entry and the form to connect / send / receive.
  Persistent Shortcut upload remains an independent switch under Local web (advanced).
- Applied the maintainer's requested short-code policy: six random digits by default, or custom
  4–12 ASCII letters/digits, case-insensitive. Codes stay in memory; deliberate custom-code reuse
  reaches the current session, while old direct URLs still fail.
- Core runner, zero-warning solution build and Windows smoke passed. The focused checks cover
  default/custom code rules, invalid custom-code replacement, real HTTP join, receipt delivery
  after raw/multipart storage, and no receipt for canceled uploads. Evidence:
  `artifacts/p9-feedback-core-tests.txt`, `artifacts/p9-feedback-smoke/smoke-result.txt`.
- Idle/active form rendering passed after correcting clipped labels/buttons and countdown text:
  `artifacts/p9-feedback-ui/`. The updated iPhone flow still needs a device retest; broader W5
  device/resource gates remain open.
- Published a new local single-file test executable at
  `artifacts/p9-device-feedback/win-x64/WinAirReceiver.Windows.exe`; its Windows smoke passed with
  a fresh config (`artifacts/p9-device-feedback/smoke-config/smoke-result.txt`). For the device
  retest, exit the old instance and reuse `--config-dir artifacts/p9-device-test/manual-config`
  so the existing receive folder and other manual settings are preserved.

## Completion Record

```text
Completed on: 2026-08-21 (automated W5 record; final P9 closure pending)
Release candidate/version: 0.3.0
Published exe: artifacts/p5w2-fresh-machine-smoke/release/win-x64/WinAirReceiver.Windows.exe

Automated verification:
- Core tests: PASS (all registered tests, including six P9 W5 tests)
- Solution build, zero warnings: PASS
- P9 smoke prepare/full: PASS / NOT_RUN (PrepareOnly PASS; full device phase NOT_RUN)
- P5W1 release verify: PASS
- P5W2 fresh-machine smoke: PASS
- Package secret/content audit: PASS
- git diff --check: PASS

W5 test mapping:
- `P9Week5SmokeTests`: P9-ROUTE-012, P9-STREAM-006, and P9-STREAM-007 are directly evidenced;
  the narrow existing-handler multipart mapping test is retained as partial evidence for the open
  P9-UP-009..011/014 rows and does not certify the real Windows token-upload lifecycle.
- Existing Windows smoke fields directly evidence P9-SEC-010, P9-SEC-011, P9-SEC-014, and
  P9-WIN-001. Missing required assertions keep P9-SEC-012/013/015/016 open.

Security:
- Authorization/traversal review: PASS for the exercised loopback hostile routes; manual/file-selection
  sibling and published diagnostics boundaries remain open
- Range/header/form hostile tests: PASS
- Join limiter/concurrency review: PASS
- JSONL/diagnostics/settings/mDNS secret scan: PARTIAL (JSONL and active-session mDNS packet PASS;
  active join diagnostics and before/during/after settings proof remain open)
- Unresolved high/medium findings: none identified; the remaining items are unexecuted evidence gaps

Resource evidence:
- Large fixture size: 262194 bytes
- Maximum/sustained server memory delta: NOT_RUN
- Concurrent downloads/uploads: loopback lease cap PASS; published mixed concurrency NOT_RUN
- Stalled-client timeout/recovery: PASS (four explicit disconnect boundaries plus injected short timeout)
- Long-run duration: NOT_RUN

Published real-device evidence:
- iPhone Safari download/upload: NOT_RUN
- iPhone Shortcut PUT enabled/disabled: NOT_RUN
- Second Windows PC: NOT_RUN
- Network/lifecycle/mutation: NOT_RUN
- RAOP playback during transfer: NOT_RUN
- Safe evidence manifest: artifacts/p9-file-exchange-evidence/p9-file-exchange-smoke.txt

Documentation updated:
- `README.md`
- `README.zh-CN.md`
- `docs/release-notes.md`
- `docs/headless.md`
- `docs/build.md`
- `docs/release-packaging.md`
- `docs/handoff.md`
- `docs/p9-test-matrix.md`
- `docs/p9-week5-plan.md`
- `docs/roadmap.md`

Known boundaries / residual risk:
- Real iPhone/second-PC/browser acceptance, published large/concurrent/60-minute runs, P7 tray
  interaction, and P8 external RAOP target are not certified. Token upload reservation/.part
  cleanup remains covered by the existing P6 path and narrow mapping test, not a full Windows
  token-route harness.

Next queue:
- Run the named P9 device/manual rows and published resource pass; keep P8.3 shairport-sync/
  hardware/timing qualification deferred until a target is available.
```

## Current Boundary After Week 5

The supported product surface is a Windows-first AirPlay 1 receiver with native Windows integration
and temporary browser-based bidirectional LAN file exchange. It is not native AirDrop, a directory
server, a public-Internet transfer service, or a background Windows service. AirPlay sender external
interop remains preview qualification work; AirPlay 2 remains deferred under the roadmap triggers.

Stop and ask the maintainer before relaxing a security gate, changing release scope/version claims,
adding a dependency, exposing Public firewall scope, or marking unavailable manual evidence as
complete.
