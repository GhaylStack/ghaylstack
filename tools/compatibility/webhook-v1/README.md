# Webhook subscription secret rehearsal

This standalone .NET 11 console works on **one isolated, nonproduction PostgreSQL 18 snapshot per invocation**. Keep it outside application startup, DbMigrator, runtime projects and generated templates. It changes only `webhooks."Subscriptions"."ProtectedSecret"`. There is no schema change or key rotation.

The ASP.NET Core Data Protection application name is `GhaylStack`. The forward direction authenticates `FSH.Webhooks.SubscriptionSecret.v1` and protects the same bytes with `GhaylStack.Webhooks.SubscriptionSecret.v2`. Reverse uses those purposes in the opposite order. Both directions authenticate already-converted rows without rewriting them. SQL nulls and empty strings stay distinct. Plaintext, unreadable or noncanonical envelopes and input or output exceeding 512 characters stop the operation.

## Before a rehearsal

1. Obtain authorization for every tenant in the snapshot. Stop writers, consumers and dispatchers. Keep a restricted logical backup, a matching key-ring snapshot and an independently tested restore path. Use a fresh local PostgreSQL instance with no forwarding to shared or live databases. Loopback and the database naming convention are safeguards. Only the operator can confirm actual isolation.
2. Use a trusted, immutable, read-only copy of the original ASP.NET Core filesystem key ring. Include revocation records and all historical keys needed by the rows. One unrevoked key must be active. This tool rejects encrypted XML, including certificate or DPAPI wrappers. A ring requiring an external decryptor needs a separately reviewed provisioning path. Do not strip protection, export private keys or synthesize a replacement ring.
3. Provide a dedicated login with database connect, schema usage, and table-level SELECT and UPDATE for this table alone. The lock requires write authority even for a plan. The login must match the session user and cannot be a superuser, BYPASSRLS role or effective table owner. The tool refuses row security, partitions, inheritance, views, custom triggers, rules, generated columns and foreign keys referencing the protected column. Keep existing policies intact.
4. Obtain a trusted inventory of exact, case-sensitive tenant identifiers and subscription counts, including null and empty secrets. The tool accepts 1–50,000 rows per database, positive counts, nonblank tenant identifiers up to 512 characters, and a UTF-8 request up to 1 MiB. Never split a shared database into per-tenant requests. Reconcile larger or empty snapshots separately.
5. Disable sensitive parameter logging and tracing in the isolated lab. Use a protected process environment to supply `GS_WEBHOOK_SNAPSHOT_PASSWORD`. Keep credentials, ring files and request files out of command arguments, shell history, version control and CI output. Use a fresh process environment without inherited PostgreSQL overrides.

## Request and commands

Build from this directory with `dotnet build -c Release -warnaserror`. The compiled tool needs no network access beyond the PostgreSQL listener at `127.0.0.1`. Redirect a private JSON file on standard input. This is a synthetic example for a dry run.

```json
{
  "Database": "gs_snapshot_rehearsal",
  "Role": "snapshot_operator",
  "Port": 5432,
  "KeyRing": "/mnt/readonly/synthetic-ring",
  "Tenants": { "Acme": 3, "Globex": 2 },
  "Confirmation": "isolated-nonproduction/plan/gs_snapshot_rehearsal/snapshot_operator"
}
```

Database and role identifiers use 1–63 lowercase ASCII letters, digits or underscores. The database must begin with `gs_snapshot_`. Use an absolute local directory for `KeyRing`. The confirmation is exactly `isolated-nonproduction/<command>/<database>/<role>`. Prepare each command's request separately after reviewing the previous result. Duplicate and unknown fields fail validation. A missing command defaults to `plan`.

| Command | Expected result |
| --- | --- |
| `plan` | Authenticate every nonempty value and simulate forward conversion. Roll back without writes. |
| `apply` | Repeat all checks, write needed conversions, compare every row with the expected result and commit. |
| `verify` | Require every nonempty value to authenticate under v2. |
| `plan-rollback` | Rehearse the reverse direction using a fresh inventory. |
| `rollback` | Convert every v2 value to v1, including rows inserted since the forward run. |
| `verify-rollback` | Require every nonempty value to authenticate under v1. |

Example commands in a POSIX shell, with private files held outside the checkout.

```sh
tool=bin/Release/net11.0/GhaylStack.WebhookUpgrade.dll
dotnet "$tool" < /private/plan.json
dotnet "$tool" apply < /private/apply.json
dotnet "$tool" verify < /private/verify.json
```

Inspect aggregate counts between commands. A successful plan can report pending rows. A completed verification must report zero pending. Exit 0 indicates completion, 1 indicates refusal or failure, and 130 indicates observed cancellation. The tool uses bounded commands, a 15-minute operation token and Ctrl+C handling. A nonzero exit or interrupted commit requires fresh verification before any retry.

## Recovery and limits

Each operation uses a single transaction with a nonwaiting SHARE ROW EXCLUSIVE table lock. It checks the actual database, login, table shape and complete tenant inventory before fetching ciphertext. It stages every replacement and verifies the protected round trip before issuing parameterized updates guarded by ID, tenant and original value. A mismatch or failure before commit rolls the transaction back. Identity, audit and other application columns stay untouched. PostgreSQL still creates normal MVCC versions on updates.

For reversal, keep the newer application stopped, refresh the entire inventory and matching trusted ring, then run `plan-rollback`, `rollback` and `verify-rollback`. The original plaintext is preserved. New ciphertext is randomized. If verification is impossible, retain evidence privately and restore the tested database and key snapshots together in isolation. A full restore also discards later inserts.

No lock spans commands or databases. A reviewed plan does not freeze an intervening edit with the same row counts. The purpose authenticates an envelope without binding it to a particular row. The tool relies on a trusted snapshot and cannot detect a prior exchange of two otherwise valid envelopes. Empty values offer no evidence of ring identity. There is no distributed cutover, live dual reader, production mode or automatic recovery across databases.

## Tests

Run `dotnet test tests -c Release` for offline tests. They create temporary synthetic keys and delete the fixtures. They do not open a database.

The opt-in test command is `dotnet test tests/postgres -c Release --filter Category=PostgreSQL`. Provide `GS_WEBHOOK_TEST_PORT` and `GS_WEBHOOK_TEST_ADMIN_PASSWORD` only to that process, pointing to a fresh disposable PostgreSQL 18.7 instance on loopback with the default `postgres` maintenance login and database. Missing inputs fail the test. The fixture creates a unique database and non-elevated login, exercises both directions and rejection paths, and drops its own resources. Destroy the disposable instance after the run even if interrupted. Never supply shared credentials.
