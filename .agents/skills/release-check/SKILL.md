---
name: release-check
description: Audit next GhaylStack CLI/template release readiness; does not publish, tag or bypass main protection.
argument-hint: "[ProposedVersion]"
---

# Release readiness for source-owned distribution

Read .agents/rules/distribution-and-releases.md and testing-and-ci.md. This is maintainer-only when src/Tools/CLI and templates/ exist.

1. Confirm the release version is new and has not been published. Published v1.0.2 packages/tags are immutable.
2. Inspect changelog, README English/Arabic, Known Limitations, GitHub Pages docs and package IDs.
3. Run python templates/manifest.py --check and review the explicit package allowlist. Regenerate only intended tracked paths; no secrets, private files or build output.
4. Pack the template and CLI, inspect .nupkg contents, source attribution and package metadata.
5. Generate clean applications for Aspire+React, backend-only, minimal and selected experimental mobile variants; validate renames, builds, basic smoke and third-party notices.
6. Require real Backend CI, Frontend CI, Template Smoke Test and Windows consumer acceptance on the target SHA, plus security scan outcomes and honest test counts.
7. For NuGet.org publication verify owner policy, workflow identity, OIDC, hashes and public indexing. Check GHCR image tags independently if containers are in scope.
8. Obtain explicit publication authorization. Do not dispatch publishing, overwrite tags, change visibility or claim public download success from local checks.

**Result:** release matrix with each evidence URL/commit, risks, blockers, owner approval and go/no-go. A document alone is not a release.
