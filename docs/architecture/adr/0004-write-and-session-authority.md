# ADR 0004 · Fail closed when a write or grant cannot be authorized

**Proposed for the 2.0 review**

## Reservation and replay

An endpoint that accepts an idempotency key must acquire its reservation before invoking a mutation. When the reservation store cannot establish ownership, return HTTP 503 with `Retry-After` set to one second and invoke no write handler. Keep the existing rules for malformed keys, conflicting payloads, concurrent owners and cached responses. A caller retrying a transient failure must reuse the original key and request. Verify the actor, target tenant and operation on every request before returning protected content.

The endpoint filter protects participating operations. A failed acknowledgement after the business commit is a different failure mode. Before repeating any state change, verify the durable result against its operation or business identity. A cache entry by itself cannot prove that an invoice, payment or external effect was committed exactly once.

## Sessions and delegated access

The route owner and request owner must agree. A rejected conflict must leave both sets of active session identifiers unchanged. Check these sets as an authorized operator and check both original user tokens through a protected profile. Keep the operator list separate from self-service session access.

Look up the principal, tenant and durable grant at use time. A stale cache or unavailable authority confers no permission. Lock each terminal transition so that simultaneous end attempts cannot each issue restored credentials. Revoked or expired authorization cannot be revived by an old token. Preserve protected audit records while excluding credentials, raw grant URLs and personal fields from ordinary telemetry.

## Consequences and tests

Lost availability of the reservation or permission store may delay work. Count denials and dependency outages without high-cardinality identifiers. Exercise unavailable Valkey, response replay, cross-tenant grants, revocation with a warm cache, routing to shared and dedicated databases and two simultaneous end requests. Test any credential or data protection key transition before changing an existing installation.
