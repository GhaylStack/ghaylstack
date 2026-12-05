---
name: add-permission
description: Add or modify a permission across contracts, handlers, route guards, tenants and tests.
argument-hint: "[Module] [Action]"
---

# Add a permission safely

Read .agents/rules/security.md, tenants-and-permissions.md and the affected module.

1. Verify the business action needs a new permission rather than an existing resource/action pair.
2. Add to the module's Contracts authorization constants and register according to existing IModule conventions.
3. Attach authorization metadata to endpoints and enforce it at data scope, not only in frontend visibility.
4. Add or update role/permission assignment UI only for authorized administrators.
5. Verify default denial for new/unauthorized roles and unaffected behavior for existing roles; include department scope and delegated role cases.
6. Test matrix: root admin, ordinary tenant user, cross-tenant user, disallowed department, expired delegation and impersonation (as applicable).
7. Document permission migration/rollout implications, including whether existing installations need an explicit grant or seed update.

**Do not** create broad wildcard permissions merely to simplify testing.
