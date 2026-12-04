> Resolved 2026-07-11 — merged into docs/design/p6-files-and-diagnostics.md, docs/legal-notes.md, docs/release-packaging.md, docs/release-notes.md, and implemented/tested in src/WinAirReceiver.Core/Raop/RaopCompatibilityKey.cs, src/WinAirReceiver.Core/Raop/RaopPrivateKeyLoader.cs, src/WinAirReceiver.Poc/Program.cs, src/WinAirReceiver.Windows/ReceiverHost.cs, tests/WinAirReceiver.Core.Tests/ParserSmokeTests.cs, tests/WinAirReceiver.Core.Tests/Program.cs, and scripts/package-release.ps1.

# 01 - RAOP Key Embedding

Context:

- `docs/roadmap.md` now prioritizes embedding the well-known AirPort Express RAOP key as a 0.1.1 fast-follow.
- `docs/design/implementation-guidance.md` confirms the key should be embedded as product compatibility material, not shipped as a loose `.b64` file.
- The external key-file override remains.
- `DevelopmentRaopKeyAutoDetect` should be removed.

## Questions For Fable 5

1. Should the embedded key live as a source constant or an embedded resource?

   Current leaning: source constant in a clearly named Core type such as `RaopCompatKey`.

   Tradeoff:
   - Source constant is easy to inspect and test.
   - Embedded resource keeps the large literal out of ordinary code flow, but adds resource-loading mechanics.

   Requested ruling:
   - Preferred storage form.
   - Preferred namespace/file name.
   - Whether tests should assert byte length/hash only, or also assert successful load into existing key loader.

2. What exact fallback order should the receiver use?

   Proposed:
   - If `settings.RaopKeyFile` is configured, load that file.
   - Else load embedded compatibility key.
   - If external key path fails, fail startup rather than silently falling back, because the user explicitly configured it.

   Requested ruling:
   - Confirm or adjust fallback order.
   - Confirm whether a bad configured external key should block startup.

3. How should logs describe key source without leaking material?

   Proposed log fields:
   - `raopKeySource = "external_file"` or `"bundled_compat"`
   - `bytes = <length>`
   - no path, no base64, no hash by default

   Requested ruling:
   - Is `bytes` acceptable?
   - Should external key path be omitted entirely, basename-only, or redacted path?
   - Should diagnostics summary say "Bundled RAOP compatibility key: true"?

4. What final provenance wording should ship?

   `implementation-guidance.md` gives a template but leaves final wording to maintainer/legal review.

   Requested output:
   - README paragraph.
   - `docs/legal-notes.md` or NOTICE paragraph.
   - Any exact phrase to avoid, especially around Apple, AirPort Express, certification, or "private key".

5. How should release packaging report the bundled key?

   Proposed:
   - Keep the existing forbidden staged-file tokens.
   - Add manifest line `bundledCompatKey=True`.
   - Keep `secretsExcluded=True` meaning user secrets/logs/config are excluded, not that no public compatibility material exists in the binary.

   Requested ruling:
   - Confirm manifest wording.
   - Confirm whether release notes should explicitly call this out for 0.1.1.

6. What migration behavior should remove `DevelopmentRaopKeyAutoDetect`?

   Proposed:
   - Remove the property from current settings model.
   - Ignore old JSON field during load.
   - If old settings had no explicit `RaopKeyFile`, the embedded key takes over.

   Requested ruling:
   - Confirm no migration prompt is needed.
   - Confirm whether old settings version should increment.
