# Organizations module

Read src/Modules/Organizations/ and its Contracts project before changing departments, hierarchy, memberships or delegation scope.

- Determine which data is tenant-wide, department-wide and user-specific. Do not grant permissions simply because an account can view an ancestor organization node.
- Keep organization IDs and hierarchy checks server-derived, transactional and auditable. Prevent cycles, orphan references and unauthorized moves.
- Check downstream Workflows approvals, Tickets assignments, Reporting scope and Notifications audiences before changing hierarchy semantics.
- Preserve per-tenant branding boundaries; UI theme state must not be confused with authorization.
- Test two tenants, nested departments, role changes, disabled users, users in multiple scopes and historical references after a move.
