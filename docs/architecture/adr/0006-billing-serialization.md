# ADR 0006 · Serialize decisions on shared billing records

**Proposed for the 2.0 review**

## Context and decision

Billing stores records for multiple tenants in a central database. Select an explicit authorized tenant for every read and mutation. A missing or whitespace caller cannot select a global scope. Preserve the existing lower-case plan keys, currency, amounts and interval calculations. Never rewrite previously applied schema migrations to alter case conventions.

Before approving or rejecting a top-up, acquire a PostgreSQL row lock in the operation's transaction and reload any previously tracked request. The identifier is a database parameter. Use the fixed table and key defined by the billing schema. Verify authorization after acquisition. Write one terminal decision and, on approval, one corresponding invoice. On uncertain commit, use an authoritative read to compare the specific outcome before replay. An existing ambient transaction owns its own final commit.

## Verification and limits

Start two separate HTTP operations against the same pending request and hold a third database connection on that row. Observe two blocked connections before releasing the test lock. Cover approve versus approve, reject versus reject and approve versus reject. Verify the stored decision, returned identifier, tenant, invoice count and the contract-specific failure for the second operation.

A successful SQLite test covers provider-independent behavior. PostgreSQL locking and commit acknowledgement require a separate provider-specific test. Recheck timeout rates under contention and use the normal per-request cancellation budget. Avoid external callbacks inside a row lock. Deliver committed business events using the verified outbox boundary.
