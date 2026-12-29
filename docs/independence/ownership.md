# GhaylStack 2.0 work ownership and review

The reference for this allocation is `GhaylStack/ghaylstack@8ba1565bdec4e6360fae0c0ca2978efc185b7490`. Integration targets `codex/ghaylstack-2.0`. The table assigns responsibility. The evidence for a completed change is its reviewed diff, test record and candidate commit. A branch, assignment or submitted patch alone supplies no verification.

## One writer per path

Each row maps to a dedicated worktree and a branch with the prefix `codex/`. Paths in the table use `BB` for `src/BuildingBlocks` and `M` for `src/Modules`. Owners reserve individual files for each change before writing. Broad areas identify the escalation owner for an unassigned file. They confer no authority to edit another writer's reservation.

| Branch suffix | Role | Responsibility and handoff |
| --- | --- | --- |
| 01-chief | Chief Architect | Architecture decisions in `docs/architecture/adr`, boundary disputes and compatibility review |
| 02-coordination | Engineering Manager | This allocation, isolated specification handoffs and integration order |
| 03-repos | Repository Auditor | Repository census, pinned revisions, release scope, missing repositories and file inventory |
| 04-origin | Code Provenance Auditor | Comparative source analyses, reference revisions, clone review and provenance opinion |
| 05-spec | Functional Specification Engineer | Frozen behavior matrix and contract probes in `tools/independence/contracts` |
| 06-core | Core Framework | `BB/Core` public contracts, context and domain foundations |
| 07-modules | Modular Architecture | `BB/Web/Modules` discovery, lifecycle and per-host isolation |
| 08-injection | Dependency Injection | `BB/Web/Extensions.cs` and platform composition, including host registration coordination |
| 09-cqrs | CQRS | `BB/Web/Mediator/Behaviors` and OpenTelemetry mediator tracing behavior |
| 10-identity | Identity | Identity user, refresh and permission read services, shared claims and current-user middleware |
| 11-authorization | Authorization | Identity authorization, role service, user roles, role synchronization, shared permission catalog and metadata |
| 12-tenancy | Multi-Tenancy | `M/Multitenancy` and tenant resolution, including scoped tenant switching |
| 13-database | Database Architect | `BB/Persistence`, model invariants, database routing and schema drift review |
| 14-migration | Migration | DbMigrator, new migration and rehearsal tools, restore and rollback evidence |
| 15-caching | Caching | `BB/Caching`, compatible key contracts, invalidation and cache telemetry |
| 16-eventing | Event-Driven | `BB/Eventing` and `BB/Eventing.Abstractions`, outbox, transport and duplicate handling |
| 17-realtime | Realtime | `BB/Web/Realtime`, connections, presence and authorized channel delivery |
| 18-storage | Storage | `BB/Storage`, object access, file policy, quota and attachment integrity |
| 19-integration | Integration | `M/Webhooks`, `BB/Web/Idempotency`, `BB/Web/HttpResilience` and HTTP compatibility |
| 20-security | Security | Independent authentication, isolation, key handling and dependency risk review |
| 21-admin | Admin Frontend | `clients/admin` operator workflows and bilingual accessibility checks |
| 22-dashboard | Dashboard Frontend | `clients/dashboard` organization workflows and bilingual accessibility checks |
| 23-mobile | Mobile | `clients/mobile` compatibility and evidence separated by platform and device |
| 24-templates | CLI and Templates | `src/Tools/CLI`, `.template.config`, `templates`, generated project verification |
| 25-ecosystem | Ecosystem Integration | Interoperability tests for the repositories identified by 03 and external consumer compatibility |
| 26-devops | DevOps | CI, isolated Docker and local startup, release lock implementation and required check configuration review |
| 27-validation | Automated Testing | Independent acceptance suites, negative cases, regressions and sensitive-logic coverage |
| 28-performance | Performance | Baseline and candidate throughput, latency, resource and allocation measurements |
| 29-compliance | License and Compliance | SBOM, direct and transitive dependency licenses, asset attribution and unresolved obligations |
| 30-quality | Independent Quality Director | Independent per-component decisions, final report, failure assignments and reassessment |

The integrator coordinates shared files including package versions, lockfiles, solution membership, global host entry points, generated manifests and workflows. Reserve these explicitly with their area owner, including when a separate integration branch already carries a patch. The inventory must account for all other modules, workers, jobs, clients, dependencies, generated artifacts, embedded assets and binaries. For an uncovered path, 03 records the gap and 02 assigns its review before it can enter release scope. Unknown origin remains `UNVERIFIED`.

## Handoffs and dependency order

1. **Freeze scope and behavior.** Teams 03, 04, 05, 20, 27, 28 and 29 pin source and reference revisions, tool versions, test inputs, environment and existing failures. Record every affected caller of a shared building block. Keep old code and reference comparisons in Team A. Freeze reproducible acceptance cases before each rewrite.
2. **Separate implementation.** Give Team B a fresh context with the approved contract, failure cases, observable data formats and test expectations. Record packet digest, author, recipient and allowed files. Exclude prior implementations, reference source and comparison output. A worktree shares Git history and cannot enforce access isolation. Use an isolated input directory for authors and let the integrator apply the patch to the assigned branch. Document any access limitation or exposure for independent review.
3. **Agree shared contracts first.** Coordinate Core, module discovery, mediator, storage and cache contracts with their consumers. Agree on tenancy, persistence and the upgrade path before changing state. Resolve permission keys with 10, 11, 12 and 15 together. Home-tenant authority must survive data-scope changes. Recheck authorization after role or group revocation. Connect event producers, realtime consumers, background jobs and webhooks only after their wire and tenant contracts agree. Validate both API and DbMigrator composition.
4. **Exercise consumers.** Run the independent baseline suite on the candidate and compare API, job, event, storage and database behavior. Verify both web clients in Arabic RTL and English, mobile by available target, linked repositories, CLI generation, generated application builds, Docker and local startup. Record unsupported environments and blocked cases separately. A pre-existing failure stays visible.
5. **Review each change.** Use a small pull request targeting the integration branch. Record baseline and patch SHAs, paths, behavior IDs, risk, compatibility exceptions and retirement conditions, test commands, exit status, evidence location, reviewer, unresolved items and rollback procedure. Keep a local change distinct from a published pull request. Review overlapping history before integration. Rerun impacted checks after every internal merge and attach results to the combined SHA. Rebuild the complete evidence set on the final candidate.

## Stop and recovery

Stop affected integration on tenant leakage, lost permissions or data, unprotected secrets, destructive schema changes or failing mandatory checks. Keep sensitive logs and protected backups outside the repository. Never use production data for migration trials. Only DbMigrator applies migrations. Preserve applied migrations, original notices, historical Git objects and required third-party materials.

For a failed internal change, record the offending SHA and dependents, suspend affected consumers, and prepare a reviewed revert commit on the integration branch in reverse dependency order. Preserve history. For stateful changes, first determine whether the previous application can safely read all new writes. Rehearse recovery with isolated backups of databases, files and protected keys, reconcile pending events and validate tenant-specific counts, permissions, checksums and decryption. If safe restoration has not been demonstrated, keep the change blocked and assign corrective work to 14 and the affected owner. Rerun affected suites after recovery.

## Independent decision

Agents 04, 20, 29 and 30 review the same candidate. Component authors cannot attest their own independence. Record conflicts and obtain separate independent review for affected work. A confirmed disqualifying finding yields `NOT INDEPENDENT`. Missing or stale evidence prevents approval and yields `VERIFICATION INCOMPLETE` when no failure has been established. Only complete evidence for every mandatory criterion, including independent score at least 9.5/10 and at least 90% sensitive-logic test coverage, permits `VERIFIED INDEPENDENT`. Assign each failure to the responsible owner, retain the failed result, and repeat review on the corrected commit.

Bind `GHAYLSTACK-INDEPENDENCE-CERTIFICATION.md` and `ghayl-independence-gate` to the audited SHA. Verify required-check enforcement separately from workflow existence. Passing the gate still requires explicit project owner approval before merging to main or publishing.
