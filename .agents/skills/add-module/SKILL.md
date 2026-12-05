---
name: add-module
description: Introduce a bounded domain module with separate runtime/Contracts projects and tested host registration.
argument-hint: "[ModuleName]"
---

# Add a new domain module

**Use when:** existing modules cannot own the domain. Obtain an explicit business reason. Read .agents/rules/architecture.md, security.md, tenants-and-permissions.md and database-and-migrations.md.

1. Audit existing Identity, Multitenancy, Organizations, Workflows, Reporting and other modules to avoid duplication.
2. Choose one existing module as a concrete structural reference, e.g. src/Modules/Catalog/, and follow its tested project conventions.
3. Add versioned public Contracts and a separate runtime project. Keep runtime implementation types private to this module and cross-module references Contracts-only.
4. Implement the module assembly marker, IModule service registration, permission constants, DbContext and safe endpoint mapping as needed.
5. Inspect both src/Host/GhaylStack.Api/Program.cs and src/Host/GhaylStack.DbMigrator/Program.cs. Add Mediator/assembly registrations to the required locations in BOTH. Do not assert registration is complete from only one host.
6. Add project references to src/GhaylStack.slnx, schema migrations and affected architecture tests. Do not modify existing migrations.
7. Add English and Arabic localization resources, permission/navigation plumbing and integration tests for tenant denial. Add frontend pages only with a justified user workflow.
8. Validate build, DI, architecture, new module tests and template scaffold output. Check generated names and license notices.

**Review gate:** module matrix (API / Migrator / Contracts / tests / UI / docs) with pass, fail or not applicable. Do not publish packages directly.
