# Offline deployment upgrade

Keep this kit on the historical upgrade branch, outside the application, build context and release artifacts. It handles operator-owned files only. It never starts Compose, opens a connection, executes file contents, expands variables, reads process settings or prints configuration values. It makes no changes to running deployments. A successful check establishes file compatibility within the grammar below. The application and Compose still own runtime and secret validation.

## Before conversion

1. On a trusted offline host, make a protected copy of the original deployment files. Retain the untouched originals and their permissions, ownership, ACLs, timestamps, extended metadata and backup records. Use a private, quiescent local directory outside source control and Docker contexts. Keep all parent directories under trusted control. Exclude other writers, cloud sync and log collection. Do not pass values on a command line, source a file, display a diff or log resolved Compose output.
2. Use Python 3.11+ on POSIX or 3.13+ on Windows on a filesystem supporting hard links. On POSIX the operator must own the directory (0700) and source file (0600 or 0400). On Windows confirm the directory and source are restricted to the operator and administrators before starting. The tool checks for reparse points and creates a private staging directory. It does not audit Windows ACLs. Do not use shared drives, links, junctions, network paths, parent traversals or synchronized folders.
3. Inventory all sources of settings privately, including shell and CI overrides, Compose interpolation files, overrides, container environment and mounted web templates. Shell values can override the file. The tool sees one file at a time. Convert overrides separately and remove stale definitions before rollout. Preserve the effective project name, volume names, service endpoints, prefixes, bucket paths, signing configuration, Data Protection application name, wrapping keys and complete key ring.

## Commands

Run in the protected folder using the path to the reviewed kit. Replace the illustrative script path for your machine. Each output must be a new sibling of its inputs.

```sh
python -I -B /offline/convert.py check compose .env.v1
python -I -B /offline/convert.py convert compose .env.v1 .env.v2
python -I -B /offline/convert.py verify compose .env.v1 .env.v2
python -I -B /offline/convert.py restore compose .env.v1 .env.v2 .env.rollback
```

`check` validates without writing. `convert` changes only recognized assignment names or template tokens, preserving values, comments, quoting, spacing, order, UTF-8 BOM and LF/CRLF endings. `verify` demands an exact byte match against a fresh conversion. `restore` performs that check and writes a byte-identical copy of the original. Keep both files. Reversing a prefix globally would corrupt previously canonical settings. A mismatch blocks restore until an operator reconciles drift, including rotated credentials. Use the preserved original when exact filesystem metadata is needed. New files get new timestamps and filesystem identities. POSIX permissions match the source. Windows outputs inherit private staging permissions.

On failure the command returns nonzero. Investigate privately. If the machine or process stops during publication, secure any remaining `.env-stage-*` directories as sensitive material. Reconcile output and staging links before reuse. Never overwrite the originals.

| Profile | Intended input | Required public settings, with either accepted prefix |
| --- | --- | --- |
| `compose` | Full host deployment | `API_URL`, `ADMIN_URL`, `DASHBOARD_URL`, `S3_PUBLIC_URL` |
| `api-only` | Generated Compose without the web services | `ADMIN_URL`, `DASHBOARD_URL`, `S3_PUBLIC_URL` |
| `admin` | Direct admin container | `API_URL`, `DASHBOARD_URL` |
| `dashboard` | Direct dashboard container | `API_URL` |
| `admin-template`, `dashboard-template` | Mounted `config.json.template` | All runtime fields for the corresponding portal |

The URL check accepts literal HTTP(S) origins. It does not verify DNS, certificates, CORS or service ownership. Keep the API origin configured when using browser-facing asset delivery even in the API-only variant. Validate all secrets with the target deployment's own checks before startup.

## Contract and precedence

Each recognized `FSH_` assignment becomes `GHAYL_` with its original suffix. In the earlier release a nonempty canonical value took precedence, an empty or missing canonical value fell back to the earlier name, and two unequal nonempty values blocked startup. Equal pairs were tolerated. Conversion rejects **all** duplicate destinations, including equal, empty and case-variant pairs, so no value or comment is silently discarded. Resolve both declarations on a private working copy using the verified effective value, keeping the untouched original. Converting an already canonical file leaves its bytes unchanged.

| Accepted Compose suffixes | Purpose |
| --- | --- |
| `API_URL`, `ADMIN_URL`, `DASHBOARD_URL`, `S3_PUBLIC_URL` | Public origins, signed transfers and link generation |
| `API_PORT`, `ADMIN_PORT`, `DASHBOARD_PORT`, `S3_PORT`, `MAILPIT_PORT` | Loopback bindings |
| `DEFAULT_TENANT`, `DEFAULT_LANGUAGE` | Initial tenant and language |
| `ADMIN_INACTIVITY_IDLE_MS`, `DASHBOARD_INACTIVITY_IDLE_MS`, `INACTIVITY_WARNING_MS` | Portal-specific idle timers and shared warning |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_SECURITY`, `SMTP_USERNAME`, `SMTP_PASSWORD`, `MAIL_FROM` | Outbound mail |
| `REDIS_KEY_PREFIX` | Existing cache and state namespace |

Direct portal settings use `INACTIVITY_IDLE_MS` in place of the per-portal Compose idle keys, plus `API_URL`, `DEFAULT_TENANT`, `DEFAULT_LANGUAGE`, `INACTIVITY_WARNING_MS` and admin-only `DASHBOARD_URL`. HTTPS domains, ACME contact, edge network, proxy IP and `GHAYL_REALTIME_CHANNEL` have canonical names only. Other unrelated literal assignments remain unchanged.

The input limit is 1 MiB. Use one literal assignment per line, blank lines and # comments. Separate a trailing comment from a value with whitespace. Quote spaces and # inside values. Use single quotes for a literal dollar sign. Expansions, commands, backticks, escape sequences, multiline values and unknown deployment names require manual review. Never evaluate an unsupported expression to convert it. Omission of the language setting uses the web default `en-US`. Explicit language values must be an unambiguous English or Arabic tag such as `en-US` or `ar`. Regional forms such as `ar-OM` and `en-GB` are preserved. Resolve blank expressions by omitting the setting for the default or specifying the intended tag. Durations are positive integers with no leading zeros.

Template profiles accept bare and braced variable tokens, one per required field. Keep text placeholders quoted and timer placeholders numeric. Missing, duplicate, foreign, ambiguous or misplaced placeholders block conversion. Static custom JSON fields are preserved. Run the same four commands with the appropriate template profile and new filenames. Update the actual mount and the corresponding portal's runtime environment together.

## Mixed-version operation and rollback

1. Rehearse in isolation with synthetic tenants. Verify backups and restoration. Check the current effective Redis namespace and channel on every replica, including workers. Preserve the actual namespace during this change. Do not copy the ring, change database numbers, relocate storage, alter object policies or rotate secrets as part of the key rename.
2. For a **prefixed** deployment keep `GHAYL_REDIS_KEY_PREFIX` unchanged on API and migrator. The existing prefix determines the SignalR channel. The unprefixed setting does not override it.
3. For an **unprefixed** existing fleet, pin `GHAYL_REALTIME_CHANNEL=fsh-signalr` in the deployment override for every new Compose API before it joins older replicas. For a direct API host set `RealtimeOptions__UnprefixedChannel=fsh-signalr`. Keep this override separate from the verified conversion output. Confirm the actual historical channel before use. Redis database numbers do not isolate pub/sub and different channels do not exchange broadcasts. Do not run unrelated deployments on that channel.
4. Upgrade API instances before the portals. Check cross-replica broadcasts and membership revocation in both directions, isolation for a second tenant and separate application, reconnection, existing protected material, quotas and existing file references. Stop on a failed check. No file conversion proves a live rollout.
5. Keep the pinned channel throughout mixed operation. After the last old instance is gone, schedule a coordinated drain of **all** connections, publishers and subscribers. With traffic closed, switch every unprefixed replica together to `GHAYL_REALTIME_CHANNEL=ghayl-signalr` or `RealtimeOptions__UnprefixedChannel=ghayl-signalr`, the new default. Restart, reconnect and repeat the checks before reopening. Never switch a live fleet in batches.
6. For rollback, drain again before reverting channels or binaries. Restore the previous unprefixed channel across all replicas before an older replica joins. Use the verified original configuration and matching mounted templates. Reconcile state and any intervening secret changes first. Retain database history, storage and key material. Verify service access, tenant isolation and cross-replica delivery before resuming traffic.

Run the synthetic test suite from the kit directory with `python -B -E -s test_convert.py -v`. Some filesystem checks are platform-specific. No live infrastructure or operator data is required.
