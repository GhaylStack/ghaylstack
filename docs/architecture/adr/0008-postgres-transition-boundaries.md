# ADR 0008 · Preserve the PostgreSQL migration sequence at a new assembly boundary

**Status** Proposed for isolated review. Production and release approval remain blocked.

## Decision

Build the PostgreSQL implementation from the migration identities and physical behavior of each bounded context. Preserve the configured assembly identity `GhaylStack.Migrations.PostgreSQL` so operators and generated projects can continue to resolve it. The active project is `src/Host/GhaylStack.PostgresSchema`. The old project stays in version control with original attribution and unchanged source. Exclude it from the current solution, direct project references and template content.

A single create script or synthetic history receipt cannot upgrade a partly applied database safely. All 59 original IDs, including spaces, keep separate transactional EF operations. The catalog owner has six steps, the shared billing ledger six, and the remaining eleven owners 47. A dedicated tenant has no copy of the platform catalog or shared ledger.

## Provenance

The observation team froze declarative contracts against `30a1e7f1958fcfc718bc180592ff5d0e638feab9`. The history and transition manifests are pinned by digest under `tools/independence/schema/contracts`. They contain identifiers, physical declarations, ownership, ordering and required data outcomes. Historical migration classes and method bodies are excluded. Separate worktrees implemented structural DDL, physical comparison, data transfer, transaction boundaries and read-only inspection from these contracts. The integrating engineer combined them with independent acceptance feedback.

The design-time reader creates fresh contexts with no connection string. EF and its PostgreSQL provider generate current model snapshots. The reader aborts if the historical migration assembly loads. The resulting code remains subject to review of generated code, model inputs, provider licenses and public identifiers. A reproducible generator does not establish independent authorship of all its inputs.

## Admission and execution

1. Stop writers and competing schema processes. Capture a verified, encrypted backup of every database, object store, key ring and operator configuration. Keep decryption authority outside logs. Rehearse restoration on isolated infrastructure with matching ICU configuration.
2. Confirm the configured host, database, principal, PostgreSQL version and effective search path. Use `PostgresInspection.VerifyAsync` on an already-open connection, inside the operator's exclusive maintenance window. Verify the entire relevant history and actual shape before applying any change. Unknown, out-of-order or shadowed identifiers block the operation.
3. Check the physical state of each owner including an owner with no pending migrations. Admit only a whole reachable layout. Column order, index direction, filters, computed vectors, dependencies, defaults and identity generation matter. Reject undeclared triggers, row filtering or a missing history key. Resolve extension or custom schema differences outside the upgrade.
4. Refuse ambiguous tenant assignment, non-default mute preferences that would be discarded, incompatible role claim duplicates and inbound claim references. Recheck claims under lock. For an occupied Identity outbox, require consistent local Eventing history and physical tables. Verify every transferred field and every handler before retiring either source.
5. Use the one-shot migration operator. For a reviewed conditional single-owner export use `PostgresScript.Export` with the current context. It checks the actual prefix and pending data predicates before entering EF's per-step transactions. Set stop-on-error in the SQL client. Generic provider idempotent exports skip assertions for completed owners and are excluded from this operational path.
6. Require complete history and matching physical state before issuing completion receipts or seeding. Reconcile tenants, roles, claims, subscriptions, file references, protected fields and event counts. Do not route traffic until restore, authorization and application smoke checks pass.

## Recovery and limitations

A context step is transactional. A fleet of databases does not share an atomic commit. A failure must keep writes fenced. Record the last verified owner and history digest. Reconcile completed steps and restore the entire coordinated snapshot before reactivating the previous binary. Preserve both versions of object data until the rollback window closes. Never restore just a history table.

Full reverse exports require the affected owner to be empty. An empty owner may coexist with data in a different owner. Downgrade guards also block re-creating retired Identity queues when Eventing contains work. An empty schema is insufficient evidence of data recovery. For a populated installation restore the verified backup and compare record and object digests under the prior software.

The current snapshot models today's state. Earlier transitions express their physical results as SQL and verification data. They do not reconstruct earlier EF model graphs. Historical design-time work continues against the matching archived version. Partial upgrades with unknown tenant ownership require external reconciliation before retrying.

The physical comparison assumes PostgreSQL 18 catalog capabilities, including enforced constraints. Checks on PostgreSQL compiled to WebAssembly do not verify native ICU behavior, concurrency, real roles, volume durability or the managed provider. Those require isolated native runs and independent review. No production database is authorized by this decision.
