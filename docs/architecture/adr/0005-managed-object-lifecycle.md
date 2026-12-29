# ADR 0005 · Separate upload authority, publication and retirement

**Proposed for the 2.0 review**

## Decision

Treat a browser upload grant as authority to create one pending object within a tenant. Sign the media type and the create-only condition. Keep the backing origin private. The application resolves public and private reads by current asset, policy, visibility and revision. Revalidate these facts for metadata, range requests and every grant redemption. Denials must reveal no storage location or cacheable private metadata.

Use a server-only immutable snapshot for finalization. Compare the declared policy with actual bytes, bind the scan to that content and recheck its digest. A trusted clean verdict permits publication. A positive result stays in private quarantine. A missing scanner or uncertain result blocks publication. Keep the final path outside all client write grants, including prior visibility roots addressable before upgrade. Preserve the display filename. Store proof tied to the operation, tenant, lifecycle, file and digest.

## Recovery and accounting

Publish conditionally under a locked asset revision. Recheck live and restorable references before any cleanup. The ordinary meter owns one debit and one eventual refund for an actual stored asset. Moving equal verified bytes between visibility roots must not change that total. A lost commit acknowledgement requires a fresh locked read. Credit only a confirmed debit after a proven rollback. Uncertain charges and unverified prior copies require explicit reconciliation.

Retain the pending object through the grant lifetime, maximum active write time and clock allowance. The scheduled worker must obtain a fresh tenant scope, re-read the row under a lock, verify the exact object and require evidence before removal. A missing or contradictory record blocks destructive cleanup. Keep a separate durable inventory for receipts that outlive their rows and interrupted attempts. This inventory is a release requirement.

## Operational consequences

Run the scanner in an isolated network with current definitions, resource bounds and a health check. Review the chosen definition image and its licensing separately. The production cutover requires the entire origin to be private, compatible clients, bounded PUT lifetimes, a verified old-grant drain and a tested joint restore of database, object versions and key material. A private origin may still contain an obsolete public-prefix policy. Test anonymous denial from outside the application before reopening access.

See the [upgrade rehearsal](../../independence/upgrade-and-rollback.md). Validate late writes, duplicate PUTs, a marked harmless document, quarantine, conditional changes, stale grants, restore, purge, concurrent create and delete, and lost storage or quota acknowledgements.
