# ADR 0002 · Separate the actor, data tenant and organization scope

**Proposed for GhaylStack 2.0** · 29 December 2026

## Context

A customer signs in to their own tenant. A platform operator may perform a permitted action in another tenant. A worker can process a queued event after the originating request has ended. These three paths must produce consistent access decisions, tenant-specific data access and traceable audit records.

This affects [Identity](../../../src/Modules/Identity/), [Multitenancy](../../../src/Modules/Multitenancy/), [Organizations](../../../src/Modules/Organizations/), the shared persistence and event infrastructure, and every handler that reads or mutates tenant data. Identity and Multitenancy can share a stable contract without either importing the other runtime.

## Decision

Make three facts explicit at the point of use. Keep the existing identity, tenant and organization contracts. Introduce a new contract only if one of these facts cannot be represented safely in an existing boundary.

| Fact | Authority | Required invariant |
| --- | --- | --- |
| Acting subject and home tenant | Validated identity and server-side session | Grant lookup belongs to the subject’s verified home tenant |
| Effective data tenant | Tenant catalog plus permitted request scope or validated job envelope | Install the tenant before resolving tenant-aware storage |
| Organization and department scope | Server-maintained memberships, assignments and active delegations | Visibility of a parent unit conveys no automatic right to approve or change its children |

### Resolve and authorize

* Resolve the tenant for unauthenticated account flows using the documented client contract. Treat tenant selectors as routing input. Preserve the distinction between missing required input, failed authentication and an authenticated denial.
* After authentication, enforce the verified subject first. A permitted platform operation may select another data tenant for one operation. Preserve the operator identity, grant checks and audit attribution. An ordinary signed-in user stays in their own tenant.
* Evaluate tenant activation and subscription validity using the same injected UTC clock and billing policy for sign-in, request enforcement and status. The end of validity is inclusive. Grace starts immediately after that instant and ends inclusively. Notify clients of remaining grace, rounded upward. A renewal extends the later of the current instant and the existing entitlement. A separate authorized adjustment has no billing side effects.
* Enforce every permission attached to a route group or endpoint. Keep fallback and default authorization aligned. Check resource ownership, organization boundaries, approval assignment and delegation expiry separately before any effect. Route visibility in a client is presentation only.
* Scope a derived decision by every input that can change its answer. Separate direct and group-derived grant calculation from department-specific checks. Revocation tests must cover warm and cold reads, all serving processes, concurrent changes and a pending cache fill. Verify these properties with real shared infrastructure before changing the deployment topology.

### Preserve scope beyond a request

Reuse the existing tenant-aware persistence boundary and explicit global-entity marker. Require a reason and tenant-enforced access rules for every shared table. Migration and provisioning work must establish a fresh scope for each tenant. Do not reuse a data context across tenants.

A background operation resolves its own tenant context from trusted state. For a shared database, drain storage once and dispatch each row with its tenant identity. For dedicated databases, visit each distinct database and resolve the correct store before constructing consumers. Return to the previous context on every exit. Preserve event IDs, correlation, retries and consumer deduplication across deployment versions.

Realtime delivery, exports, object storage operations, report branding and webhook processing must carry the same effective boundaries as synchronous handlers. On session changes, clear user-specific state and refresh tenant branding and subscriptions. Use the existing localization resources and preserve Arabic direction, English layout and accessible focus restoration during reauthentication.

## Alternatives and consequences

A single ambient tenant value is convenient for ordinary requests but cannot express both actor and target during authorized support. Embedding every effective grant in a long-lived access token delays revocation. Re-querying all grants on every request increases database load. Retain server-side decisions and bounded caching, with explicit invalidation and a measurable upper bound on stale decisions. Treat any unverified revocation window as a release blocker.

A separately deployed identity service would require a new availability model and a change to transaction boundaries. The current in-process modules can express the required isolation, with end-to-end tests to verify that choice.

## Independent implementation and rollout

1. The analysis team records observable inputs, output types, side effects, compatibility obligations and negative cases against an immutable baseline. Reviewers keep source comparisons and restricted evidence separate from implementation briefs.
2. A different author works from the behavior contract and public interfaces in an isolated context. Record the specification revision, author, touched paths and tests. Record any exceptions to isolation explicitly.
3. An independent verifier compares the candidate against the baseline and available upstream revisions. Review syntax, semantic behavior, dependency closure, generated projects and shipped assets. A similarity score alone cannot establish independence.
4. Rehearse backup, restore, upgrade and rollback in isolated copies. Preserve the existing identity keys, membership links, authorization decisions, files, audit attribution, protected data and applied migrations. Follow [the state compatibility guide](../../STATE-COMPATIBILITY.md). New identifiers require an explicit transition with an owner and a removal condition.
5. Bind acceptance, provenance, dependency and security evidence to one commit. Keep release disabled for unresolved origin, functional regressions, insufficient evidence or missing owner consent.

## Required independent tests

| Scenario | Positive case | Denial or recovery case |
| --- | --- | --- |
| Account and session | Valid sign-in, refresh and authorized impersonation return | Locked or disabled account, invalid second factor, revoked session, expired refresh |
| Grants | Combined direct and group grants satisfy every declaration | One missing grant, revoked group membership, expired delegation |
| Tenant scope | Authorized support sees only its selected tenant | An ordinary user cannot access a different tenant by changing request fields |
| Lifecycle | Last valid instant and last grace instant remain admitted | Next instant is blocked, disabled tenant stays blocked, renewal reopens access |
| Storage and work | Correct database, object, recipient and audit identity | Failure, retry and cancellation cannot leak context or duplicate a durable effect |
| Compatibility | Old state, bilingual clients and generated consumers still work | Restore known records and attachments, reconcile writes and verify rollback |

A reviewer who wrote a replacement cannot approve that component's independence.
