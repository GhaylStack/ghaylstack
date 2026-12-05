---
name: review-dependencies
description: Evaluate a NuGet, npm, GitHub Actions or Docker update for compatibility, advisories, license and regression risk.
argument-hint: "[PackageOrImage] [ProposedVersion]"
---

# Review a dependency upgrade

Read .agents/rules/security.md, database-and-migrations.md and distribution-and-releases.md. Use current authoritative advisories; never assume a major upgrade is safe from SemVer alone.

1. Locate the locked version and every consumer. Identify transitive dependencies and license notices.
2. Check vendor release notes, supported .NET/Node/Expo matrix, security advisories and known behavior changes.
3. Rate impacts: tenant authorization, EF migrations, localization, UI, Android/iOS, Docker/Linux and generated-project compatibility.
4. Keep PostgreSQL 18.7 until explicitly approved with collation/search ranking validation; do not quietly change the pinned image.
5. Prepare rollback/resolution and build/test matrix, including cache and lockfile consistency.
6. Open a focused PR, run gated tests and review the resulting package manifest. No auto-merge, no unreviewed security exception.
7. Update NOTICE/THIRD-PARTY-NOTICES and licenses when licensing or redistributed assets change.

**Output:** current/proposed versions, verified sources and dates, benefits, risks, tests, license state and recommendation.
