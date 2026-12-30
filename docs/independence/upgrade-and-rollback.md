# Upgrade and rollback rehearsal

Use the [dedicated workflow](../../.github/workflows/ghayl-data-rehearsal.yml) to test a reviewed, schema-preserving candidate against the frozen source. The [driver](../../tools/independence/rehearsal/run.py) has no deployment target, database argument, customer backup input or artifact upload. Never send a customer backup to CI.

## Run the test

1. Confirm that the candidate commit is available in this repository. Keep `BASE_SHA` pinned to `8ba1565bdec4e6360fae0c0ca2978efc185b7490` and set `CANDIDATE_SHA` to the full reviewed commit in the workflow. The driver checks all three checkouts, migration identifiers and the entire migrations project tree. A schema change requires a separate reviewed migration and validation plan.
2. Run `python -B -m unittest discover -s tools/independence/rehearsal -v` from the repository root. These offline tests cover input guards, integrity failures and reporting. They do not exercise PostgreSQL.
3. After review, push the driver and the workflow change together on `codex/qa-rehearsal`. Only pushes touching that workflow on that branch trigger the job in the public upstream repository. Use the existing run's rerun control for the same commits. A driver-only edit requires a new reviewed workflow change to test that edit.
4. Check the run URL, driver SHA, actual baseline and candidate SHAs, build output, phase summaries and final job result. Save this non-sensitive evidence with the change review. A skipped, cancelled, stale or failed run cannot establish recovery.

The job uses the SDK in `global.json`. Both releases, the probe and the webhook operator audit direct and transitive packages at low severity and above. Warnings and unavailable audit data stop the build before the job creates test credentials or starts a container. Keep the failure evidence if the frozen release cannot be restored. Resolve it in a separate reviewed change and repeat the comparison. Previous runs that allowed a warning on the historic build establish no package assurance.

The upstream PostgreSQL 18.7 Alpine, Valkey 9.2.1 and RustFS 1.0.7 digests match the repository's base images. The workflow tests the integration stack and ICU settings, without rebuilding the production images' maintenance layers.

## What the job measures

The runner generates new credentials, starts PostgreSQL with networking disabled, and shares only its isolated loopback namespace with the other containers. It publishes no ports. Every recovery starts with a separate cluster, bucket and key store. Each product executable runs in a fresh process. The database commands run with the disposable cluster administrator's rights because DbMigrator owns DDL and extensions.

| Phase | Actions and required evidence |
| --- | --- |
| Baseline | Run the baseline DbMigrator with `apply --seed` and Development-only `seed-demo`. Confirm the shared catalog has root, acme and globex with no external connection strings. Add one synthetic private object, disabled webhook and linked audit event per administrator. |
| Freeze and backup | Keep the API and all workers stopped. Capture all table digests and metadata, a custom `pg_dump` archive, the ordered Valkey key ring and all fixture objects. Check the backup digests and recheck the source after the dump. Destroy this isolated stack. |
| Upgrade | Restore the original archive with `pg_restore --single-transaction --exit-on-error` into an empty database. Restore keys and files before starting the candidate. Verify the baseline read, apply the candidate twice without seeding, and require identical evidence after each pass. |
| Candidate recovery | Back up the upgraded copy. Restore it to another empty stack. Verify it again using the candidate assemblies. |
| Rollback | Even after a candidate failure, restore the untouched pre-upgrade backup to a fourth isolated stack. Verify it before and after running the old DbMigrator with `apply`. A successful rollback cannot turn an upgrade failure into a pass. |

The [SQL inventory](../../tools/independence/rehearsal/snapshot.sql) includes empty tables, duplicate rows, soft-deleted rows, sequence positions, columns, indexes, constraints, extensions, encoding and ICU version. It compares every applied migration identifier with the checked-out source. `list-pending` alone only enumerates the catalog's pending migrations. A change to a role assignment, password hash, tenant key, audit identity or protected value changes the row digest even if the row count stays constant.

The [.NET probe](../../tools/independence/rehearsal/probe/Probe.cs) checks administrator role ownership, verifies valid and invalid passwords through ASP.NET Identity, checks the audit actor and UTC instant, compares RustFS object inventories, private keys, bytes and content types, and recovers a distinct protected value per tenant with that build's real webhook protector and caching registration. Losing a key or changing its purpose, application name or prefix must fail. The test key is `rehearsal:DataProtection-Keys`. Only counts and aggregate SHA-256 digests leave the test process. Archives and generated credentials stay in the runner's memory or disposable containers. Expect different digests between independent runs because credentials, keys, identifiers and timestamps are randomized.

## Recovery decisions for an operator

The zero-loss condition in this trial is a **write freeze**. The following checklist is for an independently authorized maintenance window. The CI driver must remain isolated.

1. Inventory the exact current binaries, configuration, catalog, shared databases, each dedicated tenant database, authentication settings, storage buckets and versions, policies, database roles and grants, and the key-ring provider, database, prefix and application name. Record the recovery point and recovery time objectives, reviewer and rollback owner.
2. Block writes at ingress, drain in-flight work, pause jobs, outbox delivery, uploads, callbacks and key rotation, and verify that no other writer remains. Record the last acknowledged business events and replication positions. If a freeze cannot be maintained, establish and rehearse a lossless, ordered replay path before proceeding.
3. Capture a consistent encrypted backup set for **all** databases, roles and grants, object versions and metadata, key rings, wrapping keys and required configuration. Include older key versions and revocations. Protect access separately from the application. Record checksums, UTC boundaries and the relationship between each database, tenant and object store. A database dump alone cannot recover encrypted webhook values or object bytes.
4. Restore the set to empty isolated destinations first. Remap every tenant connection to its isolated counterpart before allowing an executable to access the catalog. Disable network egress and callbacks. Restore the exact original Data Protection application name and prefix. If changing the prefix, retain and verify the old ring and copy its complete ordered contents before any process can generate replacement keys.
5. Compare per-tenant records and constraints, sign in with authorized test accounts, verify role and cross-tenant denials, retrieve protected data and file versions, and check audit attribution. Apply the reviewed DbMigrator once with a dedicated DDL identity. Keep API accounts unprivileged and leave all demo seeding disabled. Repeat consistency and readiness checks before routing traffic.
6. **Stop on any mismatch.** Preserve the failed copy for private investigation. With writes still fenced, switch back to the untouched original set or a verified fresh restore of that set and restart the matching old binaries. Verify catalog routing, roles, audit identities, object bytes, protected values, pending work and readiness before reopening traffic. Never downgrade a partially migrated database in place.
7. **If writes were accepted after the recovery point**, keep traffic fenced. Preserve both states, recover and reconcile every acknowledged change including uploads, key changes and external delivery effects, and verify the reconciled set before reopening. Restoring the old dump alone would lose those writes.

A successful run proves only this synthetic shared-database scenario at the recorded commits. Dedicated tenant databases, deployment-specific encryption and ACLs, browser/API authorization, production-scale performance, point-in-time replay and post-cutover writes need their own evidence. No production recovery or release approval follows from this workflow.
