# Workflows module

Read src/Modules/Workflows/ and related permission Contracts before changing approvals, assignments or SLA/delegation behavior.

- Enforce workflow state transitions server-side with explicit role/organization eligibility.
- Verify who can delegate, duration boundaries, effective/expired delegations, reassignment and escalation precedence.
- Approval audit trail must remain attributable and tenant-scoped. Double-clicks/retries must not approve twice.
- Notifications and jobs must preserve transaction and tenant scope; do not send an approval event before persistence succeeds.
- Test pending/approved/rejected/expired cases, race conditions, policy changes, out-of-scope actors and both Arabic/English presentation.
