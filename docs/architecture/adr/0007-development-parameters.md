# ADR 0007 — Scope local credentials to the development host

Proposed for the development branch. Production rollout is blocked.

## Context

The local migrator, API, storage initializer and browser sign-in flows must agree about the resources they share across restarts. A constant password in source or in a production browser bundle would expose the account to every reader.

## Decision

Only a development AppHost in run mode may generate missing local credentials. Use Aspire secret parameters with persisted defaults there. Supply configured values first. Deployment and other environments require operator configuration. Do not log resolved parameters.

| Input | Consumers |
| --- | --- |
| `Seed:DefaultAdminPassword` | Migration and first administrator creation |
| `Seed:DemoPassword` | Local demonstration seeder and the two development servers only |
| `Parameters:rustfs-user`, `Parameters:rustfs-password` | Object store, private bucket initializer and API |
| `HangfireOptions:UserName`, `HangfireOptions:Password` | API job dashboard |
| `GHAYL_WEB_PFX_PASSWORD` | Local web servers when explicitly supplied |

Keep the demo credential separate from every administrative or production credential. The local picker can expose it to a browser on the same machine. Run only on a trusted workstation with disposable demo accounts and loopback origins. Never proxy the development server to the public network. Local secret persistence is a developer convenience and does not replace a deployment secret store.

## Existing installations

Preserve the existing resource prefix and volumes. Back up the data, key ring and operator-managed settings before trying a different host on an isolated copy. Transfer the existing values through the configuration keys above. When operating on existing storage, do not rely on a newly generated value to unlock it or reset a previously seeded account. Return to the original host and its original settings if access fails. Never remove volumes or regenerate keys as a recovery step.

## Verification still required

Rehearse startup on a disposable workstation, restart with the same persisted parameters, exercise explicit overrides and verify the existing objects and account logins. Confirm the production build excludes the picker. A successful build alone does not exercise the Aspire runtime or persistence.
