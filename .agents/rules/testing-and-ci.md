# Tests and CI evidence

GhaylStack main protection uses four stable required check names:
- Backend CI
- Frontend CI
- Template Smoke Test
- Windows consumer acceptance

Do not bypass, rename or remove these gates without an approved protection migration. Additional CodeQL / security checks are useful, but may be conditionally emitted and should not be confused with stable branch checks.

Verification checklist by path:
- Backend: Release build with warnings as errors; relevant unit/architecture/integration tests, including tenant denial and migration/permission cases. Integration tests require Docker.
- Web: build/lint both relevant apps, Playwright browser tests for behavior, Arabic/English layouts and narrow screens.
- Mobile: npm test, typecheck and lint; device/emulator test when real device-specific behavior is changed.
- Distribution: check templates/content-files.txt against templates/manifest.py; run three scaffold variants and verify generated source builds. Verify public packages independently for actual release.
- Windows: GitHub hosted acceptance installs from NuGet, scaffolds and builds generated source, and exercises launcher preflight; it does not prove Docker Desktop Linux containers actually launched.

Record the commit/ref, command, environment, result and known limitations. Never cite an old test count as a current run. Do not call an unrun test passed. Screenshots alone are not functional acceptance.
