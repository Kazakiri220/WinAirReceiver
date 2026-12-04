# Design Docs — Index & House Rules

These documents translate the roadmap (P6–P9 in `docs/roadmap.md`) into implementation-ready
technical frameworks. They are written to be handed to an implementer (human or Codex) who has
**not** internalized the whole codebase. Read this file first: every phase doc assumes the rules
below and does not repeat them.

Phase docs:

- [P6 — Files & First-Run Reliability](p6-files-and-diagnostics.md) (0.2)
- [P7 — Native Windows Experience](p7-native-windows.md) (0.3)
- [P8 — AirPlay Sender](p8-airplay-sender.md) (0.4 preview; external-target qualification paused)
- [P9 — Bidirectional LAN File Exchange](p9-bidirectional-file-exchange.md) (0.4 release priority)
  - [Week 1 — Domain and security foundation](../p9-week1-plan.md)
  - [Week 2 — Streaming HTTP download](../p9-week2-plan.md)
  - [Week 3 — Windows coordinator and exchange UX](../p9-week3-plan.md)
  - [Week 4 — Bidirectional integration and real-device acceptance](../p9-week4-plan.md)
  - [Week 5 — Hardening and release qualification](../p9-week5-plan.md)
  - [Canonical P9 test matrix](../p9-test-matrix.md)
- [Implementation Guidance](implementation-guidance.md) — Fable 5 rulings on the open questions
  (upload limits, key-embedding hygiene, WinRT route, RAOP timing packet formats, acceptance
  criteria) plus the historical P6-first execution order. Read it for technical rulings; use
  `IMPLEMENTATION_CONTROL.md` for the current P9-first queue.
- [Fable 5 Responses](fable-responses.md) — edge-case rulings answering every question in
  `docs/fable-guidance-requests/` (01–06), with the dissemination discipline for merging them back
  into the phase docs. The only still-open item is the RAOP key provenance wording (maintainer text pass).

Status as of 2026-07-23:

- P6 and P7 are implemented and verified; their design documents remain the durable security and
  architecture record.
- P8 has working loopback/self-target, encryption, retransmit, target-discovery, and MQTT
  foundations. Its external shairport-sync/hardware/drift qualification remains open and is paused
  without renumbering or discarding that history.
- P9 is the current execution priority. Its documents are implementation specifications; no P9
  roadmap checkbox may be marked complete until the corresponding code, tests, and required manual
  evidence exist.

Paths and type names in an unimplemented slice are prescribed defaults. Diverge only for a concrete
compatibility reason, document that reason, and keep all plans/tests consistent.

---

## House rules (non-negotiable)

These are the invariants that make this codebase what it is. A change that violates one of them is
wrong even if it compiles and the feature works.

### 1. Zero external NuGet dependencies

`Core`, `Poc`, and `Windows` currently reference **no** third-party packages. Protocol, crypto,
mDNS, RTSP/RTP, ALAC, diagnostics — all hand-written. Do not add a NuGet package to solve a phase
task. If a task seems to need one, stop and raise it as a decision point (see each doc's
"Decision points" section). There are exactly two sanctioned grey areas, both called out where
they arise:

- **Windows SDK WinRT projections** (P7). Accessed by moving the host TFM to
  `net10.0-windows10.0.<build>`. This pulls in Microsoft-shipped SDK projection assemblies, *not*
  a NuGet supply-chain dependency. Treated as acceptable, but it is a decision the maintainer signs
  off on because it raises the minimum OS build.
- **Elliptic-curve crypto for AirPlay 2** — deferred, not in P6–P8. Do not introduce it here.

Platform BCL (`System.*`), Windows SDK P/Invoke, and COM interop are all fine and encouraged —
that is how WASAPI is already done.

### 2. Threat model: all network input is attacker-controlled

Every byte arriving over a socket is chosen by an adversary on the LAN (the 0.1.0 audit and
`docs/code-review-0.1.0.md` establish this). The receiver has no password by default. Consequences
that every new parser/server MUST honor:

- **Validate-then-parse.** Check ranges and sizes *before* using a length/count to allocate or to
  drive `checked` arithmetic. See `RaopAudioFormat.TryCreate` and `RtspMessageReader` (0.1.0
  hardening) for the reference pattern.
- **Bounded allocations.** Never size a buffer directly from a client-supplied length without a
  sanity cap. An upload endpoint (P6) reintroduces exactly the class of bug the audit closed —
  stream to disk with a running cap, never buffer the whole body.
- **Per-message wide catch.** A loop that processes untrusted messages catches broadly around the
  *body* of one message, logs it, drops that message, and continues. It must never let one bad
  message kill the accept loop / receive loop / connection. Narrow `catch when (ex is A or B)`
  filters are how the 0.1.0 DoS bugs escaped; prefer a wide catch that records and continues at the
  per-message boundary, with narrow filters only where you can enumerate every expected type.
- **Timeouts and connection caps.** Any new listener gets read/idle timeouts and a concurrent-
  connection cap from day one (RTSP got these in 0.1.0; do not ship a new server without them).

### 3. Structured logging + redaction is mandatory, not optional

- Log through `IStructuredLogger.Log(level, stage, event, details, sessionId, remoteIp)`.
- Add a new stage constant to `LogStages` for each new subsystem (e.g. `Http`, `FileReceive`,
  `Sender`, `Smtc`).
- **Everything is redacted by default posture.** Never log key material, decrypted session keys,
  AirPlay passwords, full `Authorization` headers, raw artwork/file bytes, or full filesystem paths
  that could contain secrets. New sensitive field names must be covered by `SensitiveLogRedactor`
  (it is recursive + case-insensitive). If you add a field that could carry user content, add a
  redaction test alongside it.
- Anything exported to the user (diagnostics zip, web status API) goes through the redactor, not
  around it. `Windows/DiagnosticsLogExporter` is the reference; note audit item L4 warns against
  serializing snapshots that bypass the redactor.

### 4. Core stays host-agnostic; Windows-specific code lives in the host

- `WinAirReceiver.Core`: protocol, crypto, audio contracts, networking, diagnostics — no WinForms,
  no `%APPDATA%`, no COM UI, no registry. Cross-platform-shaped even though we ship Windows-first.
- `WinAirReceiver.Windows`: tray host, WASAPI, DPAPI, firewall/NLM COM, WinRT, settings storage.
- Seam is an **interface defined in Core, implemented in the host** — exactly like `IPcmAudioSink`,
  `INowPlayingSink`, `IRtspRequestAuthenticator`, `IDacpRemoteControlSink`. Every phase task that
  touches both layers defines its seam this way. This is what keeps the logic testable without a
  Windows UI.

### 5. Tests: hand-written runner, granular assertions, register in `Program.cs`

- Tests live in `tests/WinAirReceiver.Core.Tests`, are registered in `Program.cs`, and return
  `bool` / `Task<bool>`. The runner propagates a non-zero exit code on failure.
- The audit's top finding was a *missing* test (wrong-password acceptance). Treat "the negative
  case" as a first-class deliverable: for every "accept valid input" test, write the matching
  "reject malformed / oversized / hostile input" test.
- Avoid one giant `return a && b && c && ...` where a failure can't be localized — split assertions
  or return early with a distinguishing value. New parsers get a malformed-input test table.
- `InternalsVisibleTo("WinAirReceiver.Core.Tests")` already exists; internals are testable.
- Host-only code (COM/UI) that can't run in the headless test project: put the *logic* behind an
  interface, test the logic with fakes, and cover the COM/UI implementation with a manual smoke
  script under `scripts/` (follow the `p5w*` pattern).

### 6. Style & build hygiene

- SPDX header on every `.cs` file: `// SPDX-License-Identifier: GPL-3.0-or-later`.
- `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`, `AnalysisLevel=latest` are on
  (`Directory.Build.props`). **Builds must be zero-warning.** A warning fails the build.
- Match surrounding style: file-scoped namespaces, `sealed` by default, expression-bodied where the
  codebase already does, comments only for constraints the code can't express (the threat-model
  notes on the 0.1.0 fixes are the model — say *why the bound exists*, not *what the line does*).

### 7. Settings, security余项, and the key decision

- New user settings go through `WindowsReceiverSettings` + the settings store, with settings-layer
  validation (name/port ranges — audit L7) and DPAPI (`WindowsDataProtector`) for anything secret,
  `[JsonIgnore]` on the plaintext.
- P6 also carries the already-approved 0.1.0 follow-ups (nonce single-use, remove Basic, connection
  cap, WinForms global handlers) and the **RAOP key embedding** decision. Those are specified in the
  P6 doc so they land in the same milestone; they are not re-derived here.

---

## Verify commands (repo-local SDK)

```cmd
:: quick unit tests
cmd /c .\.dotnet\dotnet.exe run --project .\tests\WinAirReceiver.Core.Tests\WinAirReceiver.Core.Tests.csproj

:: solution build (zero warnings required)
cmd /c .\.dotnet\dotnet.exe build .\WinAirReceiver.sln --no-restore -p:OutDir=artifacts\design-verify\

:: full release verification
cmd /c scripts\p5w1-release-verify.cmd -NoRestore

:: whitespace
cmd /c git diff --check
```

Run the quick tests after each unit of work; run release verification before calling a phase done.
