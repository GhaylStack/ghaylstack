---
description: Read-only review of a GhaylStack change against relevant rules and tests before merge.
---

# Code review

**Input:** branch/PR, files changed, expected behavior and available CI logs.

1. Establish the exact diff against main. Identify backend, contracts, frontends, templates, migrations and cross-cutting changes.
2. Read AGENTS.md plus only the matching .agents/rules/. Inspect existing implementation and tests to avoid speculative claims.
3. Check cross-module boundaries, authorization, tenant/organization scope, secrets, migrations and licensing. For UI check Arabic RTL/English, themes and accessible states.
4. Check new paths against template manifest and .template.config whenever product-distribution files were affected.
5. Review reported CI checks on the correct commit; distinguish source tests, mocked E2E, live integration and Windows launcher preflight.
6. Write a concise report with evidence per finding and specific file:line references when available. Do not fix or merge unless assigned.

## Output

- Blocking findings (severity, location, impact, recommended correction).
- Non-blocking concerns.
- Verified passes and missing coverage.
- Recommendation: request changes, approve for merge after checks, or require further evidence.
