# Historical host compatibility check

This standalone kit is for the transition review. Keep the kit and every adapter binary outside the 2.0 distribution. A normal build does not import this target. Do not merge this branch into the product or use its binaries as deployment artifacts.

## What it checks

* The public inventory records 29 extension signatures across seven assemblies from the pinned previous host. The earlier caller is a Git commit in this repository. The assembly names, declaring types, method names, return types, generic constraints, optional arguments and parameter types are checked with reflection against an isolated compilation of the candidate.
* The workflow checks out the caller and candidate separately. Only the second compilation explicitly imports `Bindings.targets` and sets `GhaylHistoricalHost=v1`. The adapter adds forwarding members on the exact declaring types. It disables packing and rejects publish and pack targets.
* The test driver builds the historical consumers, substitutes only the listed framework assemblies inside those disposable test outputs and runs unchanged caller binaries. It requires each selected class to execute, a green result for every selected case and the same test assembly SHA-256 before and after execution. A failed build, missing class, absent signature or skipped test blocks this check.
* This is a contract test for the listed .NET extensions. It cannot establish compatibility for unlisted callers, unmodified runtime binaries without the overlay, live transports, stored objects or all generated projects.

## Operational cutover

Use the declarations in `contracts.json` to move source consumers to the canonical entry points and rebuild them. Keep deployed older binaries with their matching previous framework until all consumers are rebuilt. Inventory jobs, workers, generated projects and separately maintained extension call sites. Validate affected environments with a cold start, authorization and tenant selection, application and database health, browser preflight and cross-replica membership revocation. Keep the original deployment available until rollback is verified.

The historical unprefixed Redis channel is used by the adapter for a caller that supplies no replacement. While versions coexist, explicitly set `RealtimeOptions__UnprefixedChannel` to the recorded channel on every unprefixed host. A nonempty cache prefix always wins. Set the same prefix on all replicas and keep the key ring untouched. Stop senders and drain sockets before switching all replicas to the new dedicated channel. Restore that recorded setting and reconnect clients on rollback. Rehearse this with synthetic tenants on separate infrastructure.

Retire the kit only after the source inventory is clear, all external consumers have been rebuilt and verified, no old hosts or dependent workers remain, and the owner has closed the rollback window. Keep Git history and the earlier release notices.
