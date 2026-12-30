# 0009. Isolate the fresh-installation contract

**Status** Experimental, test only. Owner authorization covers separate development and testing. No release, migration, external deployment or change to running installations is authorized.

## Decision

The review branch starts from `3519e7372392259bb87cd529f0cd0423f07af404`. The supported line keeps its historical client and stored-name contract, including its own acceptance tests. The two revisions must never be deployed against a common database or object store. Keep this draft separate from the supported integration branch.

The profile name, role name and role-claim name on this branch are `GhaylUser`, `GhaylRole` and `GhaylRoleClaim`. Only the profile is registered as a public upload identity in addition to the tenant theme. The role names do not grant access to folders. Issued avatar paths use `uploads/ghayluser/` under the provider's public key root. A URL alone cannot establish permission to delete an object.

Application identity is optional and advisory. Only `X-Ghayl-App` is accepted in the reserved application header family. Alternate names, repeated fields and comma lists must fail before dispatch. A missing tenant cannot select the documentation default. Dashboard login cannot target the root by submitted or active tenant ID. Authentication, authorization, rate limits and second-factor processing still belong to their established layers.

An explicit alias, a permissive CORS switch or an unsafe allowlist prevents endpoint registration. Default, development and production profiles restrict CORS. Browser clients must retain the documented headers for tenant, authentication, conditional requests, idempotency and realtime negotiation. Custom providers that conceal the presence of empty configuration objects cannot be assumed to enforce that distinction.

## Containment

The API denies direct executable startup and requires the development fixture's database ownership check before configuring tenant databases. The API and middleware suites each start their own disposable PostgreSQL and RustFS containers. Each fixture compares its own live connection string with the configured target in memory. Missing and reconfigured targets are rejected. Settings alone cannot grant that authorization. This is a development guard against accidental operation. It does not protect against an actor who can change the code or its in-process registrations.

The standalone migrator refuses entry. Host build targets refuse packaging and publication. Do not use the template, deployment scripts, binaries or host projects from this branch for distribution. Do not apply this experiment to customer backups or production. No migration, snapshot or prior attribution is modified. Discard the disposable fixture after validation.

## Evidence and exit conditions

The independent contract test commit is `2c3534574d02634884cb5e005bb58e864209fdd9`. Before implementation the isolated assembly and full project both reported 54 passes and the same 48 intentionally differing outcomes across 102 cases. The differing outcomes concern registration (24), request admission (18) and stored names (6). The original suite remains on the supported line. In the experiment public request and registration assertions replace the private compatibility helper checks. Hosted login cases retain all client combinations, with rejection of any alternate hint. The avatar test uses the same byte-level scenario on both lines.

Nothing here certifies an upgrade. A separate decision must cover client adoption, existing audit identifiers, keys and protected payloads, file ownership, event consumers, caches, tenant isolation, lossless restore, rollback, legal attribution and independent quality review. Require the full evidence gate and explicit owner approval before any broader use.
