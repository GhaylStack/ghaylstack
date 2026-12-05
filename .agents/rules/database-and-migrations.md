# EF Core, PostgreSQL and safe migrations

- Current baseline: EF Core 11 with a custom PostgreSQL 18.7 Alpine image (ICU). Do not upgrade database or SDK versions without an explicit compatibility, collation/ranking, performance and rollback assessment.
- The one-shot GhaylStack.DbMigrator owns applying migrations and seeding. APIs must not migrate databases on startup.
- Before adding a migration inspect src/Host/GhaylStack.Migrations.PostgreSQL/, the affected module's DbContext, existing migrations and the DbMigrator README.
- Migrations may affect the tenant catalog and tenant-specific databases. State which tenant scope and privilege level is required.
- Treat destructive schema updates and data transforms as breaking by default. Write a logical backup, restoration, index and rollback plan. Do not amend applied historical migrations.
- Respect tenant filters, delete behavior, concurrency tokens and existing EF conventions. Never bypass BaseDbContext isolation to fix a test.
- Validate data migrations using synthetic and representative edge-case data. Check timezone handling, unique constraints, index changes and ordering.
- Do not assume PostgreSQL minor upgrades preserve ICU collations. Any upgrade requires data-specific ordering checks.
- Use explicit cancellation and bounded operations for potentially expensive queries.

Run appropriate architecture and integration tests with the Docker image and add migration verification to release notes when deployed data can be affected.
