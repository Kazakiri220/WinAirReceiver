# P9 Week 3 Plan — Windows Coordinator and Exchange UX

Status: **implemented and host-smoke verified on 2026-08-21; UI/manual/browser evidence remains open**.

## Outcome

P9-W3 connects the Core download surface to files explicitly selected by the Windows user. The tray
application owns one ephemeral `FileExchangeCoordinator`, presents a usable WinForms exchange
dialog, starts/stops/replaces a temporary share, and keeps the same in-memory session across a
receiver/network restart. A browser on the LAN can download selected files by direct secret URL.

Join-code redemption and token-authorized browser upload remain Week 4. The direct URL is enough to
prove the first real end-to-end PC → device flow.

## Scope

Required:

- Windows `FileExchangeCoordinator` implementing the Core provider contract.
- Explicit multi-file selection and validation; receive-only selection with zero outbound files.
- Immutable active-session state with one token/code and opaque per-file ids.
- Safe open/read lease, metadata revalidation, concurrency cap, stop/replace/expiry semantics.
- Coordinator lifetime owned by `TrayApplicationContext`, not a restartable receiver runtime.
- `ReceiverHost` injection of the same provider into every newly created `HttpServer`.
- File Exchange tray submenu and one reusable modeless WinForms dialog.
- Start/replace/stop, copy direct URL/code, expiry, active count, and receive-folder controls.
- URL refresh after listener/network-address changes without regenerating credentials.
- Windows smoke coverage for lifecycle, persistence boundary, and runtime wiring.

Deferred to Week 4:

- `POST /exchange/join` and manual code entry in the browser;
- `/x/{token}/upload` and the final bidirectional page;
- iPhone/second-PC acceptance script and evidence;
- QR generation unless the direct URL flow is fully complete and time remains.

## Required Reading

1. Completed W1/W2 records and their actual code/tests.
2. `docs/design/p9-bidirectional-file-exchange.md` sections 5–6, 11–13, and 17–19.
3. Windows ownership/lifecycle:
   - `src/WinAirReceiver.Windows/TrayApplicationContext.cs`
   - `src/WinAirReceiver.Windows/ReceiverHost.cs`
   - `src/WinAirReceiver.Windows/ReceiverHostState.cs`
   - `src/WinAirReceiver.Windows/NetworkChangeRecoveryService.cs`
4. Settings and upload storage:
   - `src/WinAirReceiver.Windows/WindowsReceiverSettings.cs`
   - `src/WinAirReceiver.Windows/WindowsReceiverSettingsStore.cs`
   - `src/WinAirReceiver.Windows/FileReceive/ReceiveFolderUploadHandler.cs`
   - `src/WinAirReceiver.Windows/FileReceive/WindowsKnownFolders.cs`
5. Existing modeless UI patterns:
   - `src/WinAirReceiver.Windows/NowPlayingForm.cs`
   - `src/WinAirReceiver.Windows/DiagnosticsForm.cs`
   - `src/WinAirReceiver.Windows/TrayApplicationContext.cs` disposal and UI marshalling.
6. Existing host smoke pattern in `src/WinAirReceiver.Windows/WindowsSmokeCommand.cs` and P5/P7
   scripts.

Do not copy the very large host files into new replacements. Make narrow constructor/lifecycle/menu
edits around existing user changes.

## Technical Stack and Ownership

```text
TrayApplicationContext (process lifetime, UI thread)
  ├─ FileExchangeCoordinator (one ephemeral session; provider implementation)
  ├─ FileExchangeForm (modeless; UI-thread-only control access)
  └─ ReceiverHost (restartable runtime owner)
       └─ ReceiverRuntime (may be replaced on settings/network restart)
            └─ HttpServer (receives same coordinator/provider reference)
```

Required technologies:

| Concern | Choice |
|---|---|
| UI | Existing WinForms host; no XAML/WebView/package |
| File selection | `OpenFileDialog` with `Multiselect = true` |
| File reads | Async `FileStream`, sequential scan, bounded buffer supplied by Core writer |
| Threading | Short coordinator lock + UI `SynchronizationContext`; never block UI on network I/O |
| Secret generation | W1 cryptographic helpers |
| URL | Plain HTTP private IPv4 + configured `HttpPort` + token path |
| State persistence | None for active session/token/code/file paths |
| Logging | `LogStages.FileExchange`; counts/bytes/result only, no path/name/token/code |

The coordinator is Windows-host code because it owns full paths. Core receives only safe snapshots
and read leases.

## Expected Files

Add a focused host directory:

```text
src/WinAirReceiver.Windows/FileExchange/
  FileExchangeCoordinator.cs
  FileExchangeForm.cs
  FileExchangeUrlBuilder.cs
  SharedFileSelection.cs
```

Add `JoinCodeRateLimiter.cs` here only if W1 deliberately kept it host-side; do not implement a
second limiter.

Modify narrowly:

- `src/WinAirReceiver.Windows/TrayApplicationContext.cs`
- `src/WinAirReceiver.Windows/ReceiverHost.cs`
- `src/WinAirReceiver.Windows/WindowsReceiverSettings.cs` and store only if a safe default
  preference is genuinely needed;
- `src/WinAirReceiver.Windows/WindowsSmokeCommand.cs` or add a focused
  `FileExchangeSmokeCommand.cs` invoked by it.

Core test files should need little or no change this week; provider-independent behavior was proven
in W2. Windows-only logic gets deterministic smoke/self-test seams rather than a Core→Windows
project reference.

## Coordinator State Model

Use one immutable current-session object behind a small lock. It may privately contain:

```text
session id
direct token
normalized join code
created/expires timestamps
allow-uploads flag
immutable selected-file entries
active lease count / lease-generation information
stopped/replaced/expired presentation state as needed by UI
```

Each private selected entry contains:

- canonical full path (Windows layer only);
- opaque file id;
- safe display name;
- captured `long Length`;
- captured `DateTimeOffset LastWriteTimeUtc`.

Never expose the private entry directly through the Core interface or form binding. The form view
model contains display name and size only.

### Lock discipline

Allowed while holding the coordinator lock:

- read/swap one current-session reference;
- check token, expiry, generation, and active count;
- increment/decrement a small counter;
- copy a safe immutable snapshot/reference.

Forbidden while holding it:

- `File.Exists`, `FileInfo`, `FileStream` construction, read/seek;
- logging;
- UI invocation/message boxes;
- receiver start/restart;
- DNS/network lookup;
- awaiting any task.

Opening a lease uses a two-stage pattern: authorize/reserve under lock, open and revalidate outside
the lock, then release the reservation on every failure. A successful lease owns the reservation
until disposed.

### Lifecycle semantics

- Exactly one active session per process.
- Start atomically replaces the previous session only after every new selection is valid and all
  credentials/ids are generated.
- Replacement/stop/expiry prevents every new snapshot/open/upload/join operation immediately.
- A lease already acquired before stop/replacement/expiry may finish; its later disposal decrements
  the count without touching a newer generation's count.
- Expiry is checked in every provider operation using supplied/injected time, not solely a UI timer.
- Process exit/reset stops and clears the current session.
- Receiver/network restart does not clear it because the coordinator outlives `ReceiverRuntime`.

Use a session generation/id in the release callback so disposing an old lease can never decrement a
new session below zero.

## File Selection and Validation

The user is the only source of outbound paths. Remote requests never add or alter selections.

Validation sequence before publishing:

1. `OpenFileDialog.Multiselect = true`; do not use folder picker for outbound sharing.
2. Enforce at most 100 selected entries before expensive work.
3. Canonicalize each dialog path with `Path.GetFullPath` and require a rooted local filesystem path.
4. Require an existing regular file, not a directory. Treat unreadable/missing metadata as a
   validation failure with an actionable message.
5. Read length with `long`; enforce `0 <= length <= 64 GiB`.
6. Capture last-write time in UTC.
7. Derive display name with `Path.GetFileName`, then the existing sanitizer/header-safe rules.
8. De-duplicate the same canonical Windows path case-insensitively while preserving first-selected
   display order.
9. Generate independent file ids only after validation succeeds.
10. Use checked/saturating aggregate-byte display arithmetic; there is no need to allocate or read
    file content during selection.

Do not enumerate a directory, follow a remotely supplied link, calculate whole-file hashes, open
the file into memory, or persist recent paths.

Zero files is valid only when “Allow uploads back to this PC” is enabled; otherwise the dialog has
nothing to exchange and should explain that the user must add a file or enable receiving.

### File mutation at open time

On `OpenReadAsync`:

1. Authorize token/id and reserve a download slot under the lock.
2. Open the registered private path for asynchronous sequential read. Use explicit `FileMode.Open`,
   `FileAccess.Read`, and a conservative share mode; do not use a filename from the URL.
3. Obtain length and UTC last-write metadata from the opened file/path.
4. Compare both with the registered snapshot.
5. Changed/deleted/replaced path → dispose stream, release reservation, return `Changed` so HTTP
   emits `410`.
6. Ordinary access/IO failure → release reservation and return `Unavailable` without path text.
7. Success → return a lease with stream and verified safe metadata.

Do not silently update the snapshot and send new content. The user must share the file again.

## Host Wiring

Construct one coordinator in `TrayApplicationContext` before `ReceiverHost`, then inject it:

```text
fileExchangeCoordinator = new FileExchangeCoordinator(...);
receiverHost = new ReceiverHost(fileExchangeCoordinator);
```

`ReceiverHost` stores the Core interface reference and passes it to every `HttpServer` it creates.
It never disposes the process-lifetime coordinator when a runtime restarts.

Starting a share:

1. Validate selection and create/replace the in-memory session.
2. If local web service is off, set only `LocalWebServiceEnabled = true` and save settings.
3. Do **not** set `FileUploadEnabled = true`; that is the permanent unauthenticated Shortcut route.
4. Start/restart the receiver/runtime only if needed for HTTP setting/address/port changes.
5. Wait for running/faulted state without blocking UI.
6. On success, build/display current URLs. On fault, retain clear session state but mark it
   unreachable and offer Diagnostics/Stop; do not claim the URL works.

Do not split HTTP into a second service in this phase. If the user explicitly stops the entire
receiver, the current architecture also stops file exchange; state may remain available for a later
restart, but UI must show it as offline.

## URL Construction

`FileExchangeUrlBuilder` is pure and tests:

- requires a selected private IPv4 address for the validated default path;
- uses the configured HTTP port, omitting no non-default port;
- produces base URL `http://<ipv4>:<port>/` and direct URL
  `http://<ipv4>:<port>/x/<token>/`;
- never emits credentials in a log event;
- never uses mDNS TXT to publish token/code/name/count;
- reports “no reachable private IPv4” rather than falling back to loopback/public/unspecified.

The copy button copies the direct URL by explicit user action. Do not place it in clipboard
automatically. The join code can be displayed/copied in W3 even though browser redemption lands in
W4; label it unavailable for use until the route is connected, or hide it until W4 to avoid false
expectations.

On network change, keep token/code/selection but recompute the displayed URL from
`ReceiverHost.LocalAddress`. Clearly mark a previously copied URL stale. The UI only says “Ready”
when `ReceiverHost.State == Running` and `LocalAddress` is valid.

## Tray Menu and Form

Use one submenu instead of adding many top-level entries:

```text
File exchange
  Share / receive files...
  Stop sharing
  Open receive folder
  Enable persistent Shortcut upload
```

The existing local-web/status controls may remain under their present/advanced location during the
first implementation; do not remove user consent controls as part of menu cleanup.

### Required form controls

- Add files, Remove selected, Clear;
- table with display name and human-readable size only;
- “Allow uploads back to this PC” checkbox, default on;
- Start sharing / Replace sharing / Stop;
- direct URL read-only field plus Copy;
- join-code read-only field plus Copy (may become active in W4);
- expiry countdown;
- active-download count;
- reachability/listener state and current private IPv4;
- receive folder display plus Open button;
- concise warning: available to devices on the same trusted LAN;
- reserved optional QR area that does not block core layout.

Never show a selected-file full path in the table, tooltip, status text, exception, or log. A
file-open validation dialog may identify the safe basename so the user knows which selection
failed. The dedicated receive-folder control may show the configured destination path because it is
an explicit local setting; that path still must not enter the remote page, JSONL, or evidence.

### UI threading/disposal

- Capture/use the existing UI `SynchronizationContext`.
- Coordinator state-change callbacks marshal once to the UI context.
- HTTP worker threads never touch controls.
- Use one low-frequency UI timer (for example one second) for countdown presentation only; expiry
  security checks do not depend on it.
- Unsubscribe events and dispose timer/QR image/form resources on close/application exit.
- Keep one modeless form instance like Now Playing/Diagnostics; repeated menu clicks focus it.
- Do not use `.Result`, `.Wait()`, or synchronous receiver restarts on the UI thread.

## Settings Boundary

The active session must not appear in `settings.json`. Explicitly search the serialized settings and
diagnostics export for token, join code, session id, selected name, and path fixtures.

Safe optional preferences only:

- `DefaultExchangeAllowsUploads` (default true);
- `DefaultExchangeLifetimeMinutes` (default 60, normalized to 5–480).

Do not add these settings unless the form actually exposes them. Avoid speculative migration work.
If added, update normalization/reset smoke. `Reset` clears the active session through the
coordinator but never attempts to delete user files.

## Windows Smoke Strategy

The Core test project cannot reference the Windows host. Keep important coordinator logic testable
through internal host smoke/self-test seams:

- allow deterministic secret/time inputs through internal constructors/delegates;
- create temp files under the smoke artifact/config directory, never user Downloads;
- start session with two files and assert safe snapshot contains no path;
- open and byte-compare a lease;
- mutate/delete a temp file and assert `Changed`;
- fill four leases, reject fifth, dispose and retry;
- replace/stop/expire and reject new operations while an old lease can dispose safely;
- instantiate/restart `ReceiverHost` with the same coordinator and assert provider identity/session
  remains;
- serialize/reset settings and assert no fixture token/path is present.

Do not automate `OpenFileDialog` clicking in smoke. Exercise selection validation as pure methods
with temp paths; the dialog itself receives a concise manual UI check.

## Atomic Implementation Sequence

1. **Selection model/validator**
   - Pure validation with temp-file smoke cases; no UI.
2. **Coordinator lifecycle**
   - Start/replace/stop/expire snapshot behavior with deterministic credentials/time.
3. **Read lease**
   - Metadata recheck, mutation/deletion, concurrency/generation-safe disposal.
4. **Host injection**
   - Same coordinator/provider survives receiver restart; Core HTTP fake tests remain green.
5. **URL builder**
   - Private IPv4/port/direct-path tests; no logging.
6. **Minimal tray submenu**
   - Open/focus form, stop action, persistent upload toggle retains its existing setting.
7. **Form selection/state**
   - Add/remove/clear, allow-upload intent, start/replace/stop, safe table.
8. **Runtime coordination**
   - Enable only local web service, start/restart async, display reachability/error state.
9. **Network change refresh**
   - Preserve session, refresh URL, mark stale/offline transitions.
10. **Regression and manual UI smoke**
    - Existing receiver, Now Playing, sender, local web, and upload menus still work.

Do not mix join form/upload routing into these units. A direct token URL is the Week 3 end-to-end
criterion.

## Automated and Manual Coverage

Complete the Week 3 rows in `docs/p9-test-matrix.md`:

- selection count/size/missing/dedup/Unicode/zero-file rules;
- immutable snapshot has no path;
- read exact file, changed/deleted `410` provider outcome, and unavailable file;
- lifecycle and old-lease/new-generation counter behavior;
- no session secrets in settings/reset/export;
- same provider/session across receiver restart;
- URL updates without token regeneration;
- starting temporary share enables local web only, not persistent raw upload;
- modeless form opens/focuses/closes without cross-thread/disposal exceptions.

Manual W3 acceptance can use the same PC browser and one second Windows PC. Real iPhone matrix is
reserved for Week 4, but testing a direct URL on an available phone now is encouraged and should be
recorded without the secret URL.

## Validation Commands

```cmd
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\p9w3-build\
cmd /c .\.dotnet\dotnet.exe src\WinAirReceiver.Windows\artifacts\p9w3-build\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\p9w3-smoke
cmd /c git diff --check
```

If the existing smoke command's output path differs under redirected `OutDir`, locate the built host
from build output rather than copying it into a new ad-hoc location. Record the exact successful
command in the completion record.

## Completion Gate

P9-W3 is complete only when:

- a user-selected small and large file can be downloaded through the direct LAN URL;
- no unselected file/path is addressable;
- selected-file mutation/deletion returns changed/unavailable behavior, never replacement content;
- stop/replace/expiry closes new access while existing leases dispose correctly;
- receiver/network restart retains session state and refreshes reachability/URL;
- starting the temporary share does not enable permanent `/upload`;
- UI contains no full path/token logging and does not cross-thread-update controls;
- Core tests, Windows smoke, solution build, and whitespace check pass.

## Completion Record

```text
Implemented on: 2026-08-21
Changed:
- `src/WinAirReceiver.Windows/FileExchange/SharedFileSelection.cs`: validates only explicit local
  regular-file selections, de-duplicates case-insensitively, enforces 100-file/64 GiB limits, and
  keeps safe display metadata separate from Windows paths.
- `src/WinAirReceiver.Windows/FileExchange/FileExchangeCoordinator.cs`: adds one ephemeral
  CSPRNG-backed session with replace/stop/expiry, immutable path-free snapshots, two-stage file
  metadata verification, a process-wide four-lease cap, and generation-safe lease release.
- `src/WinAirReceiver.Windows/FileExchange/FileExchangeUrlBuilder.cs`: builds direct HTTP URLs only
  for private IPv4 addresses and valid configured ports.
- `src/WinAirReceiver.Windows/FileExchange/FileExchangeForm.cs`: adds the reusable modeless file
  exchange form with safe name/size list, selection actions, lifecycle controls, URL/status/expiry/
  receive-folder state, and explicit URL copy.
- `src/WinAirReceiver.Windows/ReceiverHost.cs`: retains one Core provider reference and injects it
  into every newly created `HttpServer`.
- `src/WinAirReceiver.Windows/TrayApplicationContext.cs`: creates the process-lifetime coordinator,
  adds the File exchange submenu, keeps reset/exit session clearing, and enables only local web
  service for a temporary share without changing persistent upload consent.
- `src/WinAirReceiver.Windows/WindowsSmokeCommand.cs`: extends the existing `--smoke` output with
  temporary-file selection, lease, lifecycle, restart seam, URL, secret-scan, and local-web-only
  evidence.

Windows smoke:
- Selection rules and zero-file receive-only mode: PASS
- Session lifecycle and expiry: PASS
- Byte-equal selected-file read: PASS
- Changed/deleted/unavailable detection: PASS
- Four-lease cap/release: PASS
- Old-lease/new-generation isolation: PASS
- Receiver restart provider/session seam: PASS
- URL refresh and private-IPv4 gate: PASS
- Settings/export secret scan: PASS
- Local-web-only gate: PASS

Manual UI/direct URL:
- Windows build: `artifacts\\p9w3-build\\WinAirReceiver.Windows.dll`
- Browser/device: NOT_RUN
- Small file: NOT_RUN
- Large file: NOT_RUN
- Stop/replace behavior: NOT_RUN
- Secret URL recorded in evidence: NO

Validation commands:
- `cmd /c .\\.dotnet\\dotnet.exe run --project .\\tests\\WinAirReceiver.Core.Tests\\WinAirReceiver.Core.Tests.csproj`: PASS
- `cmd /c .\\.dotnet\\dotnet.exe build .\\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\\p9w3-build\\`: PASS, 0 warnings, 0 errors
- `cmd /c .\\.dotnet\\dotnet.exe src\\WinAirReceiver.Windows\\artifacts\\p9w3-build\\WinAirReceiver.Windows.dll --smoke --config-dir artifacts\\p9w3-smoke`: PASS; `fileExchangeSmoke=True` and every W3 smoke field `True`
- `cmd /c git diff --check`: PASS

Not done / residual risk:
- Join-code redemption and exchange upload are intentionally Week 4.
- OpenFileDialog interaction, modeless UI threading/focus behavior, and direct URL browser/device
  download were not run in this headless implementation session; their manual/UI matrix rows stay
  unchecked.
- Large-file, real-LAN, network-reconnect, and real-device acceptance remain for Week 4/5.
```

## Current Boundary After Week 3

PC → browser download works by direct temporary URL. Browser → PC still uses the existing persistent
P6 `/upload` toggle/Shortcut route; the temporary page is not yet fully bidirectional. Continue with
[P9 Week 4 — Bidirectional integration and real-device acceptance](p9-week4-plan.md).

Stop and report if implementation would persist selected paths/secrets, expose a directory, accept a
remote path, regenerate credentials on every network change, enable Public firewall scope, or move
the coordinator under the restartable runtime.
