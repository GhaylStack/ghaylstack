---
description: Coordinate multiple AI coding agents safely with disjoint file ownership, integration review and clear verification.
---

# Parallel multi-agent work / تنسيق العمل بين الوكلاء

This is a coordination protocol, **not** a command that actually starts background agents. Use your connected coding tool's real agent/worktree support when available; otherwise assign sequential work without claiming parallel execution.

## Delegate by ownership

- **Backend / Domain:** Contracts, permissions, modules, EF changes and negative authorization tests; avoid shared BuildingBlocks changes without review.
- **Web UX:** Admin/Dashboard React pages, Arabic/English localization, RTL, themes and accessibility; coordinate API contracts before wiring calls.
- **Mobile:** Experimental Expo surface; do not claim iOS or physical-device validation without evidence.
- **Quality & Security:** Architecture/integration tests, threat review, Playwright, CI and dependency/license checks. Prefer read-only review first.
- **Docs & Release:** Public guides (separate site repo), README, CLI/template manifest and release checks; publishing is a separate approved action.

## Work protocol

1. Assign a unique branch/worktree and mutually exclusive paths to each agent. No simultaneous writes to the same file.
2. Agree on the API/Contracts schema and acceptance tests before implementation. Protect module boundaries.
3. Each agent reports files changed, commands run, results, remaining risks and specific commit SHA.
4. Integrator reviews diffs and conflicts; avoid blindly cherry-picking changes from divergent branches.
5. Run all impacted CI checks on the combined SHA. Validate the source-owned template and bilingual UI after integration.
6. Merge only through the active main ruleset. Report untested behavior and blockers; never claim agents worked when no actual tasks were delegated.

**Stop:** secret leakage, cross-tenant data exposure, destructive migrations, unapproved release publication, or failing protection checks.
