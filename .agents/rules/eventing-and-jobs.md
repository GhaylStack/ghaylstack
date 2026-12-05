# Events, background processing and realtime

- Events should cross module boundaries through the established framework contracts and durable outbox/inbox patterns, not direct runtime references.
- The API registers the platform eventing infrastructure centrally. Do not duplicate an outbox store or per-module dispatcher without an architectural review.
- Every event consumer and recurring job should be idempotent or explicitly deduplicate. Handle retries, temporary failures, cancellation and dead-letter/diagnostic paths.
- Tenant, organization scope and authorization travel with the operation. Scope cache keys, job payloads, outbound notifications and SignalR audiences accordingly.
- Favor bounded retries; do not hide permanent errors with infinite loops. Use structured logs and safe correlation IDs, without user secrets.
- Realtime interfaces may use SignalR and server-sent events; preserve reconnect behavior and avoid leaking events across tenants or impersonation changes.
- Hangfire work must not assume long-lived request-scoped services. Carefully inspect DI scope, migrations and historical recurring-job cleanup.
- External webhooks should preserve signatures, idempotency, target validation and failure observability. Never turn off webhooks' security checks to make integration tests pass.

Required evidence: handler tests, idempotency tests, tenant isolation, and a failure/retry scenario. Add integration coverage when connecting to real PostgreSQL/Valkey infrastructure.
