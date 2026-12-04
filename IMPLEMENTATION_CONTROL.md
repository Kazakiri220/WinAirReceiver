# WinAirReceiver Implementation Control

This is the first document to read in a fresh implementation session. It is an index and operating
record, not a replacement for the design docs.

## Current Execution Queue

Work in this order unless the maintainer explicitly redirects:

P6 and P7 are complete. P8's self-target/encryption/retransmit/discovery foundation is implemented,
but external-target qualification is paused. The maintainer has moved file send/receive ahead as
the immediate product need.

1. **P9-W1 — domain and security foundation**
   - Core provider/snapshot/read-lease contracts with no filesystem paths.
   - CSPRNG token/file-id/join-code helpers and strict validation.
   - Bounded join limiter, route parser, and secret route sanitizer.
   - Wire sanitizer before any `/x/...` request/failure/response log event.

2. **P9-W2 — streaming HTTP download**
   - Add a narrow owned streaming response body; preserve every buffered P6 response helper.
   - Full `GET`, `HEAD`, and exactly one Range with safe `Content-Disposition`.
   - Fixed 128 KiB copy buffer, four download leases, 30-second progress timeout.
   - Prove byte equality, bounded requests, cancellation, disposal, and listener recovery.

3. **P9-W3 — Windows coordinator and exchange UX**
   - Tray-owned ephemeral coordinator implementing the Core provider.
   - Explicit multi-file selection; no directory or remote path surface.
   - File Exchange submenu/form, URL/code/expiry/reachability, start/replace/stop.
   - Preserve the same provider/session across receiver and network restarts.

4. **P9-W4 — bidirectional integration and real-device acceptance**
   - Strict rate-limited `POST /exchange/join` and mobile exchange page.
   - Token upload reuses the existing multipart reader and receive handler.
   - Keep temporary upload independent from permanent Shortcut `/upload`.
   - Add P9 smoke scripts and collect iPhone Safari/Shortcut/second-PC evidence.

5. **P9-W5 — hardening and release qualification**
   - Complete `docs/p9-test-matrix.md` and focused security/privacy review.
   - Large/concurrent/stalled/aborted/long-run resource qualification.
   - P6/P7/receiver regressions, release/fresh-machine/package verification.
   - English/Chinese docs, release notes, handoff, and truthful completion records.

6. **Resume P8.3 external qualification**
   - shairport-sync, representative hardware receivers, packet comparison, timing/sync tuning, and
     30-minute drift validation when a target/test window exists.
   - Do not renumber or erase the completed P8 preview work while P9 executes.

## Mandatory Reading Order

Read these before making roadmap-level changes:

1. `docs/design/README.md`
   - House rules: zero third-party NuGet dependencies, hostile-network-input threat model, logging
     and redaction, Core/Windows boundary, test discipline, build hygiene.

2. `docs/design/implementation-guidance.md`
   - Confirmed maintainer decisions for HTTP, receive folder, WinRT TFM bump, RAOP key priority,
     upload limits, and P8 MVP scope.

3. `docs/design/fable-responses.md`
   - Edge-case rulings for guidance requests 01-06 and the dissemination discipline.

4. The active phase document:
   - P6: `docs/design/p6-files-and-diagnostics.md`
   - P7: `docs/design/p7-native-windows.md`
   - P8: `docs/design/p8-airplay-sender.md`
   - **Current P9:** `docs/design/p9-bidirectional-file-exchange.md`

5. The current P9 execution slice and canonical tests:
   - `docs/p9-week1-plan.md`
   - `docs/p9-week2-plan.md`
   - `docs/p9-week3-plan.md`
   - `docs/p9-week4-plan.md`
   - `docs/p9-week5-plan.md`
   - `docs/p9-test-matrix.md`

6. `docs/roadmap.md`
   - Public milestone order and completion checklist.

7. `docs/decisions.md`
   - Product boundaries, non-goals, source hygiene, and post-0.1.0 direction.

## Precedence Rules

When documents disagree, use this order:

1. `docs/design/README.md` house rules.
2. `docs/design/implementation-guidance.md` and `docs/design/fable-responses.md`.
   - Prefer the more specific ruling when both apply.
3. Phase docs under `docs/design/p*.md`.
4. Active week plans and test matrices under `docs/`.
   - They decompose a phase; the P9 master design wins if a week plan accidentally conflicts.
5. `docs/roadmap.md`.
6. Guidance request files under `docs/fable-guidance-requests/`, especially any "proposed" text.

Do not silently change a Fable ruling. If implementation proves a ruling wrong or impossible, create
a new `docs/fable-guidance-requests/07-*.md`, mark the affected work `needs-fable-review`, and ask
the maintainer to route it back to Fable.

## Guidance Request Discipline

Request files live under:

- `docs/fable-guidance-requests/`

Resolved request files should move to:

- `docs/fable-guidance-requests/resolved/`

Only mark a request file resolved when both conditions are true:

1. Its rulings have been merged into the relevant phase docs in that doc's own voice.
2. The corresponding code/tests or manual-smoke checklist changes have landed.

When resolving, add this line at the top of the request file before moving it:

```text
> Resolved <YYYY-MM-DD> — merged into <docs/paths> and implemented/tested in <code/test paths>.
```

Do not delete request files; they are audit history.

## Communication Discipline

During implementation, communicate in short, concrete updates:

- Before edits: state which files or subsystem will change and why.
- During longer work: report material discoveries, risks, and verification progress.
- After each completed unit: summarize what changed, what was tested, and any residual risk.
- Do not stop to ask for routine implementation choices when the control/design docs already give a
  reasonable path.
- Ask the maintainer only for:
  - explicit product/legal wording, especially RAOP key provenance text;
  - destructive operations;
  - behavior that would change a Fable ruling or security boundary;
  - external/manual validation that cannot be performed in the workspace.

If a new issue is serious but not blocking, record it as follow-up in the relevant phase doc or a
dedicated `docs/fable-guidance-requests/07-*.md` only when it truly needs Fable review. Do not turn
ordinary TODOs into Fable requests.

## Work Record Discipline

Keep the repository's planning state accurate without creating noisy process documents:

- Update phase docs only when a ruling, acceptance criterion, or implemented behavior needs to be
  part of the durable specification.
- Update `docs/roadmap.md` checkboxes only when the corresponding implementation and verification
  are actually complete.
- Update release notes/user docs when behavior changes users will observe.
- Add manual smoke scripts/checklists under `scripts/` or `docs/` when CI cannot validate the work.
- Keep tests registered in `tests/WinAirReceiver.Core.Tests/Program.cs`.
- Fill the active P9 week's Completion Record and check its `docs/p9-test-matrix.md` rows only after
  the named code/tests/manual evidence pass; planning text is not completion evidence.
- Do not mark guidance requests resolved until docs plus code/tests or manual-smoke checklist have
  landed.
- Do not delete or rewrite audit/history documents to make the current state look cleaner.

Recommended implementation-note format for final handoff after a unit of work:

```text
Changed:
- <subsystem/file>: <behavior>

Verified:
- <command or manual check>

Not done / residual risk:
- <only if relevant>
```

## Important Rulings To Remember

- P9 file send/receive is the current priority and executes W1→W5 before P8.3 resumes.
- P9 extends the one existing hand-written HTTP server and P6 upload handler; do not introduce
  Kestrel, ASP.NET Core, `HttpListener`, a second multipart parser, or a second save policy.
- Only user-selected individual files are shared. A remote request never supplies a filesystem path,
  directory, drive, UNC name, or authoritative filename.
- One active in-memory session: 24-byte direct token, 12-byte per-file ids, 10-symbol/50-bit join
  code, default 60-minute lifetime, maximum 100 files, 64 GiB each, four download leases.
- Direct token/id matching is ordinal case-sensitive. Join-code redemption is normalized,
  fixed-time compared, and limited to five attempts/IP/minute plus 50 globally/minute.
- Downloads are streamed through a fixed 128 KiB buffer with a 30-second progress timeout. Support
  full GET, HEAD, and one byte range only; never buffer a file or implement multiple ranges.
- Token/code/direct URL/full path/filename are forbidden in logs and diagnostics. Sanitize `/x/...`
  before the existing request log, including malformed secret paths.
- Temporary session upload and permanent Shortcut `/upload` are independent gates. Starting a
  session may enable the local web listener; it must not enable permanent upload.
- Session tokens, codes, selected paths/lists, ids, and client history are never persisted. Existing
  sessions outlive a receiver runtime restart only because the tray owns the coordinator.
- URL + join code is the required P9 flow. QR is optional local-only polish and may not use an
  external service/package or block release.
- Default P9 path remains private IPv4. Do not enable default IPv6, Public firewall scope, cloud
  relay, TLS accounts, or a Windows service as incidental work.
- P6 and P7 are complete; their safety and compatibility rulings remain binding.
- RAOP key provenance/legal wording remains maintainer-owned; Codex does not invent legal text.
- RAOP key source is logged only as `external_file` or `bundled_compat`; byte length is OK; paths,
  base64, and hashes are not logged by default.
- Receiver name cap is **63 UTF-8 bytes**, not 63 characters. Truncate without splitting multibyte
  characters.
- RTSP concurrent connection cap default is **16**; overflow closes TCP immediately after a warning.
- Raw PUT and multipart uploads require `Content-Length`; chunked upload remains deferred.
- Upload aggregate quota is derived from current reservations and free space; it is not a separate
  user setting.
- Web status must not expose sender IP or selected local address.
- P7 TFM bump is confirmed for `WinAirReceiver.Windows` only:
  `net10.0-windows10.0.19041.0`.
- P7 dark mode is not required for P7.1 MVP.
- P8 MVP is system-mix loopback only.
- P8 sender NTP clock uses `Stopwatch` anchored to one UTC->NTP reading.
- P8 loopback sender acceptance requires byte-equal PCM.
- P8 external shairport-sync/hardware/timing/drift qualification remains open, paused rather than
  marked complete.

## Repository Index

Solution and build:

- `WinAirReceiver.sln`
- `Directory.Build.props`
- `global.json`
- `scripts/package-release.ps1`
- `scripts/package-release.cmd`
- `scripts/p5w1-release-verify.ps1`
- `scripts/p5w1-release-verify.cmd`
- P9 Week 4 adds `scripts/p9-file-exchange-smoke.ps1` and `.cmd`; do not claim they exist before
  that slice implements them.

Core project:

- `src/WinAirReceiver.Core/`
- Diagnostics: `src/WinAirReceiver.Core/Diagnostics/`
- RAOP: `src/WinAirReceiver.Core/Raop/`
- RTSP: `src/WinAirReceiver.Core/Rtsp/`
- RTP: `src/WinAirReceiver.Core/Rtp/`
- mDNS: `src/WinAirReceiver.Core/Mdns/`
- Audio contracts: `src/WinAirReceiver.Core/Audio/`
- Playback/Now Playing: `src/WinAirReceiver.Core/Playback/`
- Control/DACP: `src/WinAirReceiver.Core/Control/`
- HTTP/upload/file-exchange contracts: `src/WinAirReceiver.Core/Http/`

Windows host:

- `src/WinAirReceiver.Windows/`
- Tray app: `src/WinAirReceiver.Windows/TrayApplicationContext.cs`
- Receiver runtime: `src/WinAirReceiver.Windows/ReceiverHost.cs`
- Settings: `src/WinAirReceiver.Windows/WindowsReceiverSettings*.cs`
- Windows logger: `src/WinAirReceiver.Windows/WindowsStructuredLogger.cs`
- Diagnostics export/UI: `src/WinAirReceiver.Windows/Diagnostics*.cs`
- WASAPI host implementation: `src/WinAirReceiver.Core/Audio/Wasapi*.cs`
- P9 planned host ownership: `src/WinAirReceiver.Windows/FileExchange/`
- Existing receive storage reused by P9: `src/WinAirReceiver.Windows/FileReceive/`

PoC host:

- `src/WinAirReceiver.Poc/`
- PoC logger: `src/WinAirReceiver.Poc/Diagnostics/PocStructuredLogger.cs`

Tests:

- `tests/WinAirReceiver.Core.Tests/`
- Test runner: `tests/WinAirReceiver.Core.Tests/Program.cs`
- Parser/security tests: `tests/WinAirReceiver.Core.Tests/ParserSmokeTests.cs`
- Existing HTTP/upload tests: `tests/WinAirReceiver.Core.Tests/HttpSmokeTests.cs`
- P9 planned tests: `tests/WinAirReceiver.Core.Tests/FileExchangeSmokeTests.cs`
- RTSP integration tests: `tests/WinAirReceiver.Core.Tests/RtspIntegrationSmokeTests.cs`
- Network/mDNS/control tests:
  - `tests/WinAirReceiver.Core.Tests/NetworkSmokeTests.cs`
  - `tests/WinAirReceiver.Core.Tests/MdnsSmokeTests.cs`
  - `tests/WinAirReceiver.Core.Tests/ControlSmokeTests.cs`

Design and planning:

- `docs/roadmap.md`
- `docs/decisions.md`
- `docs/design/README.md`
- `docs/design/implementation-guidance.md`
- `docs/design/fable-responses.md`
- `docs/design/p6-files-and-diagnostics.md`
- `docs/design/p7-native-windows.md`
- `docs/design/p8-airplay-sender.md`
- `docs/design/p9-bidirectional-file-exchange.md`
- `docs/p9-week1-plan.md`
- `docs/p9-week2-plan.md`
- `docs/p9-week3-plan.md`
- `docs/p9-week4-plan.md`
- `docs/p9-week5-plan.md`
- `docs/p9-test-matrix.md`
- `docs/fable-guidance-requests/`

Release/user docs:

- `README.md`
- `README.zh-CN.md`
- `docs/release-notes.md`
- `docs/release-packaging.md`
- `docs/legal-notes.md`

## Verification Commands

Quick Core tests:

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
```

Solution build:

```cmd
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore
```

Whitespace check:

```cmd
cmd /c git diff --check
```

Full release verification:

```cmd
cmd /c scripts\p5w1-release-verify.cmd -NoRestore
```

P9 file-exchange smoke after Week 4 creates it:

```cmd
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore -PrepareOnly
cmd /c scripts\p9-file-exchange-smoke.cmd -NoRestore
```

Run quick tests after each unit of work. Run build and whitespace checks before handing off. Run full
release verification before declaring a phase or release candidate complete. A real-device P9 smoke
that was not run must be recorded as `NOT_RUN`/incomplete, never PASS.

## Current Caveats

- The working tree may contain unrelated user or generated changes. Do not revert them unless the
  maintainer explicitly asks.
- Some docs under `docs/design/` and `docs/fable-guidance-requests/` may be newly added/untracked in
  the current workspace; treat them as authoritative if present.
- New P9 planning files may be hidden from ordinary `git status` by a maintainer-local `docs/` ignore
  rule. Verify the files directly and do not change `.gitignore` without maintainer direction.
- Do not move guidance request files to `resolved/` until the relevant code/tests have landed.
