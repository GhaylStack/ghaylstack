---
name: create-migration
description: Design and verify a safe EF Core/PostgreSQL migration for the multitenant catalog or domain data.
argument-hint: "[Module] [SchemaChange]"
---

# Create or change a database migration

Read .agents/rules/database-and-migrations.md and tenants-and-permissions.md. This procedure is for explicitly approved schema work, never unattended production modification.

1. Inspect the affected module DbContext and current migration assembly under src/Host/GhaylStack.Migrations.PostgreSQL/.
2. State scope: tenant catalog, per-tenant module, or both. Identify impact on already-provisioned tenants and empty installations.
3. Plan additive changes first where possible; record data backfill, locks, downtime, affected indexes and collation/ordering implications.
4. Generate migration with the checked-in SDK and EF toolchain. **Never edit an already applied historical migration**.
5. Inspect generated SQL, default values, referential constraints and possible data loss. Add rollback and backup procedure for operators.
6. Use DbMigrator on an isolated test database with synthetic multiple-tenant data; verify idempotent upgrade and expected queries after schema change.
7. Add schema verification and tenant isolation regression tests; update deployment notes before PR merge.

**Stop conditions:** destructive operation without approval, failed rollback test, unknown production tenant shape, missing backup or elevated credentials in application runtime.
