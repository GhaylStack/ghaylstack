# Webhook secret transition

This directory belongs to the offline operator archive. Keep it in the provenance review. Exclude it from generated applications, release binaries, packages, container contexts and source templates. The service uses the configured Microsoft Data Protection provider. Keep the application discriminator at `GhaylStack` and retain the same approved key ring and its key-encryption credentials across the entire change.

| Build | Reads original v1 | Reads v2 | Writes | Permitted use |
| --- | --- | --- | --- | --- |
| Original peer | Yes | No | v1 | Verified v1 inventory |
| Isolated transition | Yes | Yes | v1 | Optional compatibility window with original peers |
| Product default | No | Yes | v2 | Verified v2 inventory after offline cutover |

The product purpose is `GhaylStack.Webhooks.SubscriptionSecret.v2`. Neither the app nor the bridge changes a row on read. There is no runtime version switch. Reading a v2 record through the bridge never changes its write format. An original peer cannot process a v2 record. Keep original peers and the bridge fenced off from v2 production. The transition reader alone cannot certify a completed conversion.

## Build and replay in isolation

Use the pinned .NET SDK and the approved offline package cache. Start with separate clean directories for the product and operator builds, including separate intermediate and output paths. Keep both test assemblies nonpackable and nonpublishable. Do not reference the operator project from a release host.

1. Build the ordinary product without imports. Run its full Webhooks suite, including the v2 interoperability counterpart, `WebhookSecretProtectionTests` and `WebhookDeliveryProtectionTests`. Link `tests/WebhookReleaseCompatibilityTests.cs` into a separate offline test project referencing that same default module. This checks both directions against the original purpose without adding its name to the product or generated tests.
2. In an isolated copy only, import the following at the end of the Webhooks module project under `src/Modules/Webhooks/Modules.Webhooks`. The path assumes this archive sits under `tools/compatibility/webhook-transition` at the checkout root.

   ```xml
   <Import Project="../../../../tools/compatibility/webhook-transition/WebhookTransition.targets" />
   ```

3. Reference that module from the historical replay test project. Include the unchanged archived constructor-interoperability assertions supplied by the integration owner, `tests/WebhookTransitionTests.cs` and the common delivery protection cases. Keep release-only bidirectional v2 assertions active in the ordinary product suite. No assertion needs to be edited or skipped. Both projects use the same public constructor and existing service registration.
4. Restore each isolated project from the approved cache. Run `dotnet build <test-project> -c Release -m:1 --no-restore -warnaserror` and `dotnet test <test-project> -c Release -m:1 --no-build --no-restore`. Record the source revision, artifact identity and complete test results for each variant. Reject missing cases, unexpected skips and mismatched output paths.

The import supplies the private portion of the partial type and the compiler symbol together. Either part alone fails to build. The operator module sets `IsPackable`, `IsPublishable` and `GeneratePackageOnBuild` to false and rejects overrides. Its assembly metadata includes `GhaylStack.WebhookTransition=read-both-write-v1`. Reject that marker, the operator import, the operator source, an active transition compiler definition and the original purpose in release artifacts. The marker assists inspection and carries no authorization. Keep the entire operator build outside the distribution graph.

## Freeze, convert and verify

The deployment preflight and the offline row converter are separate operator responsibilities. This library cannot attest to the database inventory, freeze a worker or authorize traffic. Keep traffic blocked until preflight has approved the exact configuration, inventory and build.

1. Inventory all API processes, workers, scheduled jobs, retries, administrative writers, tenant catalogs, shared and dedicated databases, key-ring identities and backup dependencies. Confirm the approved application identity and decryptability of the existing key ring. Never create a replacement ring to get past a failure.
2. During a verified v1 window, an optional transition build can coexist with original peers while all writers still emit v1. Finding a v2 value in an original peer's scope is a stop condition. A normal deployment never rolls directly from original writers to v2 writers.
3. Freeze subscription mutations, test deliveries, queue consumers, schedulers and retry processing across the complete inventory. Drain in-flight work and prevent old nodes from restarting. Take a consistent protected backup and verify the restoration path, including the keys needed by old snapshots. Keep the freeze in force through verification.
4. Pin the offline operator to the approved v1-to-v2 direction. Check source and target inventories against the frozen scope. Convert in place and independently verify every affected row using the v2-only reader. Preserve absent values, exact text including whitespace and Unicode, tenant ownership, row identity and the storage limit. Reconcile counts and any outstanding retries. Avoid logging plaintext, ciphertext, key material or endpoint addresses.
5. Stop on incomplete coverage, mismatched or changed rows, corrupt or unreadable values, invalid empty signing text inside a nonempty protected value, unknown application or key identity, a mixed or unexpected ring, unavailable keys, oversized output, unverified targets, operator failure or failed preflight. Keep writes and dispatch paused. Do not clear an offending secret, downgrade the reader, or send unsigned.
6. After a complete verification and successful independent preflight, pin every API and worker to the verified v2-only artifact. Confirm original and bridge processes cannot resume. Validate an authorized synthetic signed delivery before restoring normal access. Reconcile deferred jobs before retries.

## Rollback and retirement

Before conversion, remain on the verified original inventory. After a partial conversion, stay frozen and use the operator's approved recovery process or restore the coordinated backup. Never point an original peer at partially converted data.

For rollback after cutover, freeze and drain again. Include rows added or changed since cutover. Pin the reverse offline conversion, verify every target with the original-only reader and rerun the separate preflight. Restore the original-compatible fleet together only after that verification succeeds. If a backup is required, reconcile later writes and delivery attempts before resuming.

Retire the bridge from the deployment inventory once every target and restore procedure is verified, the v2-only fleet is pinned and old jobs or agents cannot restart it. Retain the restricted archive for historical replay. Retain the original and current key material and access dependencies until every rollback, backup and restore obligation that uses them has expired under the applicable retention policy. No key deletion or live change is performed by this code.
