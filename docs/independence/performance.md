# Paired performance diagnostics

This maintainer tool compares GhaylStack components at two reviewed commits on one machine. Its default baseline is `8ba1565bdec4e6360fae0c0ca2978efc185b7490`. Its default candidate is `231b250b03f6b0f499128fc181f5382b2e0604d5`. Read the source of both revisions before running them. Each build executes code from that revision.

## Reproduce

Use Git with both commits present, Python 3.12 or later and the SDK selected by both copies of `global.json`. Run from a clean maintainer checkout. Provide a short local scratch path on Windows if required. The script exports the selected directories from Git into fresh temporary directories. It builds the same driver against each revision's project references and central package versions. It leaves both source checkouts untouched.

```sh
python3 -B -m unittest discover -s tools/independence/performance -v
python3 -B -u tools/independence/performance/compare.py > paired.jsonl
```

The default is an offline diagnostic. It uses cached NuGet packages, clears restore sources and disables the online NuGet audit for these temporary restores only. It fails on missing packages. A diagnostic cannot establish dependency safety or replace strict CI. The selected graph omits Aspire, the API executable, production migrations and unrelated clients.

On a disposable runner with public package access, add `--restore-public` to enable an unauthenticated NuGet.org restore with auditing. Builds use Release with warnings as errors. The optional workflow runs only on a relevant push to `codex/qa-performance` in the public GhaylStack/ghaylstack repository. It uses one standard Ubuntu 24.04 runner and prints the JSON records to the job log. It grants read access to contents and uploads no artifacts.

To change subjects, pass `--baseline` and `--candidate` as distinct full 40-character Git commit IDs. Both must use compatible public APIs, SDK and response contracts. Use `--pairs 8`, `--pairs 10` or `--pairs 12` for longer runs. The optional `--scratch-parent` selects an existing directory for the temporary exports.

## Work and checks

The ASP.NET Core TestServer hosts the actual platform middleware, versioned Identity and Multitenancy endpoints, token service, session verification, authorization, Mediator, HybridCache and Eventing components. Two active synthetic tenants have separate users, roles, permissions and live sessions. The host issues fresh signed session-bound JWTs. The driver generates ephemeral keys and supplies no external service credentials. EF Core InMemory backs the real tenant, identity and event contexts. The application uses the in-memory caching fallback and Hangfire memory storage. The fixture omits background workers, exporters, the full audit pipeline and unrelated modules.

| Workload | One operation | Operations per timed sample |
| --- | --- | ---: |
| `tenant_status` | GET `/api/v1/tenants/me/status` alternating callers | 1 |
| `user_permissions` | GET `/api/v1/identity/permissions` alternating callers | 1 |
| `permission_catalog` | GET `/api/v1/identity/permissions/catalog` with Roles.View | 1 |
| `event_inbox_replay` | Serialize, deserialize and republish one of two previously delivered tenant events | 1 |
| `cache_hit` | HybridCache read from one of two primed tenant keys | 1,024 |
| `cache_remove_refill` | Remove a tenant key and populate it through GetOrCreateAsync | 128 |

Before timing, the driver requires 401 for anonymous catalog access, 403 for the caller lacking the grant and 200 for the authorized caller. It checks that a conflicting tenant header leaves the authenticated user's effective tenant unchanged. It verifies the tenant IDs, activation, distinct grants and exclusion of root entries from the catalog. Every timed HTTP response must match its validated reference bytes. A digest of those synthetic responses must agree across every process. The driver also checks serialization, active event tenant, restored ambient context, consumer resolutions, two initial deliveries, two persisted inbox rows, zero redelivery, cache values and factory counts.

One process hosts the client, server and instrumentation. Each pair uses a fresh process per subject. Six pairs alternate AB, BA, AB, BA, AB, BA. Each process runs the six workloads in table order with 256 warmup samples and 1,536 measured samples apiece. The driver uses two logical processors as reported by .NET, disables tiered compilation and runs one operation at a time. It requests full garbage collections outside timed windows. Build time, process launch, initial seeding and first delivery are excluded.

## Read the JSON lines

Accept a run only if the command exits successfully and emits a final `complete` record. The `inputs` and `fixture` records identify both revisions, the harness, SDK, runtime, architecture, GC mode, timer frequency and workload. A six-pair run emits 72 `trial` rows and 48 `comparison` rows. Each comparison includes the two medians, their median absolute deviations (MAD), candidate-minus-baseline paired differences, paired percentage changes and their MAD. Each percentage uses its own baseline trial. The median of these percentages can differ from a ratio of the two medians.

* `p50_us`, `p95_us` and `p99_us` are nearest-rank elapsed microseconds. HTTP timing includes client construction of each request, response reading and validation. For the two cache cases the percentiles describe batch averages per operation. They cannot estimate individual cache tail latency.
* `ops_s` measures completed operations per elapsed second in a sequential loop. Higher throughput is better. Lower latency and allocations are better.
* `allocated_bytes` and `alloc_B_op` use the process-wide managed allocation counter. `collections` reports generation 0, 1 and 2 collection counts. `live_start_B` and `live_end_B` estimate managed bytes after forced collection. `rss_start_B` and `rss_end_B` are working set snapshots. `process_peak_B` is the process peak so far, including startup and earlier workloads. Treat memory snapshots as observations. An improvement in allocations can coincide with a higher peak.

The diagnostic calls a change repeatable only when all six or more balanced pairs move in one direction by at least 10% for timings or throughput, or at least 5% and 16 bytes per operation for allocations. Paired percentage MAD must be at most half the magnitude of the median change. Each subject's MAD must be at most 15% of its median. `within_band` means every pair is below the relevant threshold. Mixed, unstable, incomplete or zero-denominator comparisons remain unresolved. These are conservative descriptive thresholds. They provide no significance test, release score or approval.

A shared runner can change scheduler load, CPU frequency and memory pressure between processes. Repeat important findings on another idle runner. This probe excludes network, TLS, PostgreSQL, Valkey, broker transport, concurrent clients and durable outbox writes. It cannot establish production capacity, steady-state process memory, a memory leak or a service-level guarantee.
