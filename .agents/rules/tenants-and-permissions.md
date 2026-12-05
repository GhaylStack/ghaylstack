# Multitenancy and organization boundaries

Modules: Multitenancy, Identity and Organizations. Always check connected behavior in Tickets, Workflows, Files, Chat, Reporting and Auditing.

1. Tenant isolation must be enforced at persistence and API boundaries; don't infer it from UI selection or tenant branding.
2. Organization hierarchy and department/role permissions narrow access inside a tenant. Audit cases where a user belongs to more than one department, is delegated an approval, or impersonates another account.
3. Only authenticated, explicitly authorized cross-tenant administrative workflows may access multiple tenants. Use the existing opt-in global entity patterns only after confirming their intent.
4. Every query, projection, search, background job, real-time channel, notification, export and file link must propagate tenant context. Do not cache data with an unscoped key.
5. When performing create/update/delete, validate server-derived tenant IDs, organization boundaries, resource ownership and appropriate permissions before mutation.
6. Add negative tests: user from tenant A cannot read B; unauthorized department cannot approve; expired delegation cannot act; cross-tenant SSE/SignalR subscriptions cannot receive another tenant's data.
7. UI locale, theme and logo are per tenant; clear cached organization branding on logout and impersonation transitions. Do not treat style changes as permission changes.
8. Work with synthetic tenants only (e.g., Acme and Globex) in tests; never copy production customer records to a development database.

Read the existing feature and architecture tests before adding a new security filter. Existing invariants take precedence over a general rule here.
