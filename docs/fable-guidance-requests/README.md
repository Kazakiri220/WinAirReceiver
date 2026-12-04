# Fable 5 Guidance Requests

Purpose: collect narrowly scoped questions that still need Fable 5 review before or during P6-P8 implementation.

These are not requests to reopen already confirmed decisions in `docs/design/implementation-guidance.md`. They are requests for tighter acceptance criteria, edge-case rulings, or implementation review points where a wrong choice would create security, interoperability, or release-risk debt.

## Priority Order

1. [01-raop-key-embedding.md](resolved/01-raop-key-embedding.md) — resolved.
   - Implemented for the 0.1.1 fast-follow.
   - Final RAOP provenance/legal wording remains a maintainer text pass, with a placeholder in `docs/legal-notes.md`.

2. [02-p6-security-carryovers.md](resolved/02-p6-security-carryovers.md) — resolved.
   - Implemented before P6.1 raw PUT because it establishes reusable server safety patterns.

3. [03-p6-raw-put-upload.md](resolved/03-p6-raw-put-upload.md) — resolved.
   - Implemented for the raw PUT MVP.

4. [04-p6-multipart-and-web-status.md](04-p6-multipart-and-web-status.md)
   - Not needed for the raw PUT MVP.
   - Main unresolved item: review gate for the multipart parser before `POST /upload` becomes user-facing.
   - Parser groundwork artifact: `docs/design/p6-multipart-parser-review.md`.

5. [05-p7-native-windows-smoke.md](05-p7-native-windows-smoke.md)
   - Needed before declaring P7 toast/SMTC work complete.
   - Main unresolved item: manual smoke pass criteria and graceful degradation rules.

6. [06-p8-sender-timing.md](06-p8-sender-timing.md)
   - Needed before implementing RAOP sender timing beyond pure packet encoders.
   - Main unresolved item: byte-layout cross-check plan, latency/sync acceptance metrics, and hardware ladder criteria.

## What Codex Can Proceed With Without More Guidance

- Building pure testable helpers such as metrics ring buffers and packet encoders.
- Host-only Windows code behind seams, with manual smoke scripts where CI cannot validate COM/UI behavior.

## What Should Wait For Fable 5 Review

- Final shipped RAOP compatibility-key wording.
- Multipart parser acceptance before it becomes user-facing.
- Any deviation from the confirmed raw PUT quota/free-space rules.
- P8 timing packet layout if Wireshark or reference comments disagree with the current guidance.
- Calling P7 SMTC/toast work done without real Windows desktop smoke evidence.
