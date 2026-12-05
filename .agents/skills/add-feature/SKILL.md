---
name: add-feature
description: Add a versioned vertical slice to an existing GhaylStack module, with authorization, Arabic/English integration and tests.
argument-hint: "[Module] [Feature]"
---

# Add a feature to an existing module

**Use when:** requested capability belongs in one of the 13 existing business modules. Read .agents/rules/architecture.md, security.md and any related module rule.

1. Inspect a similar feature under src/Modules/[Module]/Modules.[Module]/Features/ and its versioned Contracts. List affected tenants, roles and expected state transitions.
2. Define request/response and public contract first. Add a handler, matching validator and endpoint using existing conventions. Do not bypass module registration or expose internal types as cross-module dependencies.
3. Apply permission enforcement and tenant/organization filtering in the backend. Cover explicit cross-tenant and insufficient-permission denials.
4. Add persistence or events only when needed. For mutations verify concurrency/idempotency and user-facing localized error messages.
5. Add tests under the existing module test project, including success, validation, forbidden, not-found and multi-tenant cases.
6. Update Admin/Dashboard/mobile only when the capability is used there; add Arabic and English strings together.
7. Update changelog, affected guides and release notes as appropriate. Do not assume the separate public docs site was updated without an actual change in its repository.

**Exit evidence:** file list, API surface, authorization invariants, actual test/build results and whether an existing migration or deployment change is necessary. Stop for review before merging.
