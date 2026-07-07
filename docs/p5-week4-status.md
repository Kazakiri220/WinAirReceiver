# P5 Week 4 Status

## Scope

P5-W4 completes the user-facing release notes and known-issues review:

- Refresh README content so it matches the current release-candidate state.
- Document included features.
- Document known issues and current boundaries.
- Keep IPv6 and RAOP key behavior explicit.
- Mark P5 release hardening complete in the roadmap.

## Implemented

- Updated `README.md`.
- Updated `README.zh-CN.md`.
- Added `docs\release-notes.md`.
- Added this status document.
- Updated `docs\roadmap.md`.
- Updated `docs\handoff.md`.

## Current Release Boundaries Captured

- AirPlay 1 / RAOP audio only.
- Default IPv4 discovery/playback path.
- IPv6 remains explicit opt-in until real iOS IPv6 validation is possible.
- Current development/test playback requires compatible local RAOP key material.
- Fresh-machine smoke verifies repository-local `.secrets` is not pulled into isolated release smoke.
- Network transitions are best-effort recovery; seamless continuation across real network breaks is not guaranteed.
- One active sender at a time.

## Validation

- `cmd /c git diff --check`

## Result

- Result: PASS
- `git diff --check` returned success with only existing LF/CRLF warnings.
