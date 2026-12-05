# Tickets module

Read src/Modules/Tickets/, its Contracts and SLA implementation before changing service request behavior.

- Tenant and department scope govern ticket visibility, assignment, attachment access and comments.
- Preserve lifecycle transitions, escalation timers, ownership and event ordering. Background escalation must be idempotent.
- Attachments flow through Files permissions and ownership; do not trust client-provided file IDs alone.
- Coordinate updates with Workflows and Notifications without direct runtime-project references.
- Verify unauthorized user access, disabled assignees, delegation expiry, SLA boundary times and chat/notification fan-out.
