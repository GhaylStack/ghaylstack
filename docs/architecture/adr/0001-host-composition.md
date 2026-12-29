# ADR 0001 · Compose each host from explicit module contracts

**Proposed for GhaylStack 2.0** · 29 December 2026

## Context

The platform exposes one versioned HTTP API and a separate migration executable. The API serves the operator console, organization portal and mobile client. The migrator must construct the same domain services without serving HTTP traffic or scheduling application jobs.

At baseline [8ba1565](https://github.com/GhaylStack/ghaylstack/commit/8ba1565bdec4e6360fae0c0ca2978efc185b7490), both [API startup](../../../src/Host/GhaylStack.Api/Program.cs) and [migrator startup](../../../src/Host/GhaylStack.DbMigrator/Program.cs) declare the same 13 runtime modules. There are 13 contract projects paired with these runtimes. A static audit of direct ProjectReference entries found 29 cross-module references, all targeting contracts. Both hosts also select message-handler assemblies for the scoped mediator. Discovery, registration and endpoint mapping must agree across independent host instances, tests and generated applications. Changing a shared assembly affects every consumer, including projects that own an earlier copy of the generated source.

## Decision

Keep a source-owned modular monolith. Deploy the API, migrator and rendering worker separately where their operational needs differ. The API remains the public composition root. A module owns its behavior, storage, authorization declarations and translations. Other modules use its versioned contracts and integration events.

| Boundary | Owner | Permitted dependencies |
| --- | --- | --- |
| Domain and feature handlers | Module runtime | Own domain, shared primitives, own contracts, other modules’ published contracts |
| Messages, DTOs, permission names | Module Contracts project | Stable public types without persistence, validation or job infrastructure |
| Request pipeline, discovery, storage and dispatch adapters | BuildingBlocks | Framework contracts and approved libraries, independent of business modules |
| Module selection, operational features and service lifetimes | Host | Runtime entry points, contracts and platform services |
| Routes, session transitions and presentation | Admin, Dashboard, mobile | Versioned API responses, authorized event channels and local UI state |

### Keep module instances local to a host

1. Each executable selects its modules explicitly. Keep compatibility with callers that use default discovery. The supported product build must be reproducible from an explicit assembly list.
2. Validate registrations before publishing a host's module inventory. Register a declared module type once per host in deterministic order. Keep the configured instance through middleware and endpoint setup. A second host must receive its own instances and services.
3. Resolve scopes through the host container. Never construct a second root provider to discover dependencies. Effective grants, request users, tenant context and request traces belong to the current scope.
4. Keep the mediator scoped and include every selected module's request and handler assemblies. Validation belongs before mutation. On cancellation, stop work and propagate cancellation to the caller and cancellable I/O.
5. Register the event store centrally once per executable. Modules publish through the established outbox and consume idempotently through tenant-scoped handlers. Keep message identities, versioned payloads, retry behavior and diagnostic correlation stable.
6. The migrator owns schema application and seeding. It requires persistence, tenant context, caching and event-store initialization. Disable HTTP-only features and scheduling in that host. No implicit migration runs on API startup.

### Preserve the public contract

Keep existing routes, HTTP methods, error shapes, pagination, permission identifiers, DTO names and serialization behavior until a documented versioned transition exists. Keep English and Arabic resources aligned by key and placeholder. Preserve per-tenant light and dark styling, logical direction, keyboard access, screen-reader labels and reduced-motion preferences. Keep old stored state readable according to [state compatibility](../../STATE-COMPATIBILITY.md).

For rolling deployments, record effective configuration and service identities privately. Keep health checks read-only. Emit separate readiness signals for required databases and pending schema updates. Preserve trace correlation across HTTP, jobs and asynchronous delivery. Export bounded metrics by operation and outcome. Keep credentials, signed URLs and personal content out of logs and labels.

## Alternatives and consequences

Splitting each domain into a service would add network boundaries, deployment coordination and new consistency requirements without a demonstrated scaling need. A runtime package that conceals owned domain implementation would remove the generated application's ability to change it. Both options are deferred. Keeping source-owned modules makes host composition easy to inspect and requires a compatibility test for every consuming source tree.

Explicit host lists can drift. Compare both lists and mediator coverage in CI. A host with deliberately fewer modules must use an explicit capability profile. A partial permission catalog cannot revoke grants for omitted modules. Existing public static catalog APIs need compatibility tests for repeated registration and parallel hosts, including hosts with distinct module selections.

## Verification required

| Check | Required observation |
| --- | --- |
| [Architecture tests](../../../src/Tests/Architecture.Tests/) | No runtime-to-runtime dependencies, contracts remain infrastructure-free, one shared metadata identity and one event registration per host |
| Two API hosts and one migrator in the same process | Distinct service graphs, stable order, no duplicate registration or process-wide reset |
| Registration failure and retry in a fresh host | Failure stops the affected host and leaves the other host usable |
| Versioned acceptance suite | Unchanged route, authorization, error, paging and locale contracts, including group plus endpoint permissions |
| Template and ecosystem | Each supported scaffold builds in isolation, and affected product repositories pass their own consumer tests |
| Performance | Compare startup, allocations and request distributions against the same workload on the same environment |

The approver must inspect the exact tested commit and its independent evidence. This decision records the intended design. It grants no release approval.
