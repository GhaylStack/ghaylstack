# Functional contract matrix

Product revision `8ba1565bdec4e6360fae0c0ca2978efc185b7490`. This file captures one revision. Compare before and after with the same probe version. A metadata match alone cannot certify functional equivalence.

## Scope and evidence

- The generated mediator and 13 application modules registered 216 module endpoints. The platform mappings contributed 12 more, including SignalR transport routes and API documentation. The inline host mapping is counted separately.
- Permission metadata is present on 186 endpoints. The authorization middleware ran without a caller for every mapped endpoint. 214 returned 401 and 14 reached the probe boundary. No endpoint handler ran. An SSE stream still needs a valid token. The documentation result handler can permit requests even when a fallback policy exists.
- Reflection found 119 command handlers, 93 query handlers, 131 validator contracts and 361 exported non-abstract module contract types. The inventory records public property types, nullability, explicit JSON names and enum values. It does not reconstruct arbitrary serializer behavior.
- Independent behavior checks passed 21 of 23. Source scanning found 2068 probable test declarations across 18 projects. A theory can execute several cases. A declaration, path reference or permission guard does not establish that a test ran.
- The isolated probe uses a transient key provider and no configured Redis. It never starts the API server, background workers, migrations or job scheduler. The authorization scope includes the production job adapter but cannot enqueue route-mapping jobs. No production state, credentials or network services are required by the probe.
- Each module has a required tenant acceptance scenario below. Those scenarios still need data-backed integration results. Endpoint-local checks, organization scope and handler outcomes cannot be inferred from route metadata.

## Replay

Run from a trusted checkout containing the probe. Install the exact admin frontend dependencies first. Supply fresh output directories outside both trees. The candidate and baseline must each have a clean tracked product tree. Both builds target the API project and its dependencies. Full solution, Docker, browser, device, migration and template tests have separate evidence.

```text
npm ci --prefix clients/admin
python -B tools/independence/contracts/matrix.py capture --subject <baseline> --admin-deps clients/admin --out <before>
python -B tools/independence/contracts/matrix.py capture --subject <candidate> --admin-deps clients/admin --out <after>
python -B tools/independence/contracts/matrix.py compare --before <before> --after <after> --expected-before <baseline-sha> --expected-after <candidate-sha> --report <delta.json>
python -B tools/independence/contracts/report.py <after> <candidate-matrix.md>
```

Capture returns 1 for completed behavior checks with failures and 2 for incomplete evidence. Compare returns 1 for outstanding failures, missing checks or any exact contract change requiring review. Re-run capture against the candidate even when the baseline reports failures. The optional `--cache` path selects a local NuGet feed, without performing the separate online vulnerability audit. The diagnostic `--prebuilt` switch accepts previously built Release output. Its manifest is explicitly marked. Review `routes.json`, `clients.json`, `sources.json`, `behavior.json` and their hashes in `manifest.json`. Hashes detect local drift. Independent custody of baseline evidence remains necessary.

## Independent executable checks

| Check | Result | Observation |
| --- | --- | --- |
| `06.events.identity-and-order` | PASS |  |
| `06.events.factory` | PASS |  |
| `06.money.precision-and-copies` | PASS |  |
| `06.money.invalid-operands` | PASS |  |
| `06.errors.status-and-logs` | PASS |  |
| `06.errors.catalog-transition` | PASS |  |
| `06.persistence.names` | PASS |  |
| `06.persistence.redis-prefixes` | PASS |  |
| `06.localization.compatibility` | PASS |  |
| `07.declarations` | PASS |  |
| `07.lifecycle` | PASS |  |
| `07.independent-hosts` | FAIL | missing registration in another host |
| `08.options-and-receiver` | PASS |  |
| `08.service-lifetimes` | PASS |  |
| `08.proxy-loopback` | PASS |  |
| `08.proxy-exact-allowlist` | PASS |  |
| `08.proxy-reject-invalid` | PASS |  |
| `09.registration` | PASS |  |
| `09.pass-through` | PASS |  |
| `09.async-validation` | PASS |  |
| `09.validation-cancellation` | PASS |  |
| `09.independent-validation-errors` | FAIL | expected two ordered failures, got 4 |
| `09.tracing` | PASS |  |

## Module registration and tenant acceptance

The API and migrator assembly lists match the discovered module set. The order comes from assembly metadata.

| Order | Owner | Endpoints | Required behavior |
| ---: | --- | ---: | --- |
| 100 | Identity | 53 | Account, role, group and session access must use the resolved tenant. Test self-service, anonymous token flows, impersonation limits and cross-tenant denial. |
| 200 | Multitenancy | 13 | Require authorized operators for tenant management. Reject inactive tenants and invalid overrides. Test expiry, grace, separate stores, theme and provisioning paths. |
| 300 | Auditing | 7 | Filter by tenant and permission, including correlation and security views. Preserve authorized operator investigations, actor IDs and record redaction. |
| 350 | Files | 10 | Validate tenant, owner, purpose, type and visibility during presign, finalize, download, move and restore. A file identifier alone grants no access. |
| 400 | Webhooks | 5 | Bind subscriptions, secrets and retries to the owning tenant. Retain destination validation, signature verification and delivery deduplication. |
| 500 | Billing | 22 | Exercise tenant balances, plans, invoices, wallet and operator scope, including unauthorized reads and duplicate charge prevention. |
| 600 | Catalog | 28 | Keep brand, category, product, stock and image associations within their owning tenant. Verify archive, restore, concurrency and duplicate keys. |
| 700 | Tickets | 18 | Retain department scope, SLA authorization, assignment, attachments, comments, history and trash boundaries. |
| 750 | Notifications | 4 | Address only the authenticated recipient and tenant. Do not leak unread counts, read receipts or event payloads to another account. |
| 800 | Chat | 22 | Enforce channel membership and tenant restrictions on messages, mentions, reactions, direct messages, files, presence and reconnect. |
| 900 | Organizations | 17 | Verify hierarchy visibility, multiple memberships, department boundaries, delegated rights and expiration. |
| 910 | Workflows | 13 | Reject actions outside the current step, assignment, active delegation or organization. Preserve state transitions and audit trails. |
| 950 | Reporting | 4 | Apply the same tenant and organizational restrictions to discovery, preview and export, including file and PDF streams. |
| – | Platform | 12 | Check authorized hub groups, one-time SSE handoff and health disclosure. Documentation paths have a dedicated authorization-result exception. |

### Registration review

The DI provider did not expose 4 discovered validator or handler contracts directly. Nested validators can be consumed by their parent. Review standalone commands separately before treating an absent registration as intentional.

- `GhaylStack.Modules.Multitenancy.Features.v1.ChangeTenantActivation.ChangeTenantActivationCommandValidator` for `GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation.ChangeTenantActivationCommand`
- `GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme.UpdateTenantThemeCommandValidator+LayoutValidator` for `GhaylStack.Modules.Multitenancy.Contracts.Dtos.LayoutDto`
- `GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme.UpdateTenantThemeCommandValidator+PaletteValidator` for `GhaylStack.Modules.Multitenancy.Contracts.Dtos.PaletteDto`
- `GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme.UpdateTenantThemeCommandValidator+TypographyValidator` for `GhaylStack.Modules.Multitenancy.Contracts.Dtos.TypographyDto`

## API matrix

The route column expands the v1 URL segment while preserving route constraints. A dash in the method column denotes missing HTTP method metadata. Policy records identify explicit authorization, fallback authorization, or an anonymous override. Permission names omit the common `Permissions.` prefix. Multiple permissions are conjunctive. The response column lists declared status codes only. Client and integration references match normalized method/path patterns, with dynamic path segments collapsed. Each T number counts possible source test files. A blank cell means no match by this limited scan.

- Host source only, `GET /` with anonymous override `True`. The probe did not launch this host.

### Identity

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `POST /api/v1/identity/2fa/disable` | DisableTwoFactor | explicit | blocked-401 | 200, 400, 401 | admin, dashboard, T1 |
| `POST /api/v1/identity/2fa/enroll` | EnrollTwoFactor | explicit | blocked-401 | 200, 401 | admin, dashboard, T1 |
| `POST /api/v1/identity/2fa/verify` | VerifyEnrollTwoFactor | explicit | blocked-401 | 200, 400, 401 | admin, dashboard, T1 |
| `POST /api/v1/identity/change-password` | ChangePassword | explicit | blocked-401 | 200, 400, 401 | admin, dashboard, mobile, T1 |
| `GET /api/v1/identity/confirm-email` | ConfirmEmail | anonymous · limit auth | continued | 200 | admin, dashboard, T1 |
| `POST /api/v1/identity/forgot-password` | RequestPasswordReset | anonymous · limit auth | continued | 200 | admin, dashboard, T2 |
| `GET /api/v1/identity/groups` | ListGroups | fallback · Groups.View | blocked-401 | 200 | T3 |
| `POST /api/v1/identity/groups` | CreateGroup | fallback · Groups.Create | blocked-401 | 201, 400, 401, 403 | dashboard, T5 |
| `GET /api/v1/identity/groups/{groupId:guid}/members` | GetGroupMembers | fallback · Groups.View | blocked-401 | 200, 401, 403, 404 | dashboard, T1 |
| `POST /api/v1/identity/groups/{groupId:guid}/members` | AddUsersToGroup | fallback · Groups.ManageMembers | blocked-401 | 200, 400, 401, 403, 404 | dashboard, T2 |
| `DELETE /api/v1/identity/groups/{groupId:guid}/members/{userId}` | RemoveUserFromGroup | fallback · Groups.ManageMembers | blocked-401 | 204, 401, 403 | dashboard, T2 |
| `DELETE /api/v1/identity/groups/{id:guid}` | DeleteGroup | fallback · Groups.Delete | blocked-401 | 204, 401, 403 | dashboard, T3 |
| `GET /api/v1/identity/groups/{id:guid}` | GetGroupById | fallback · Groups.View | blocked-401 | 200 | dashboard, T1 |
| `PUT /api/v1/identity/groups/{id:guid}` | UpdateGroup | fallback · Groups.Update | blocked-401 | 200, 400, 401, 403, 404 | dashboard, T3 |
| `POST /api/v1/identity/impersonation/end` | EndImpersonation | explicit | blocked-401 | 200, 400, 401 | dashboard |
| `GET /api/v1/identity/impersonation/grants` | GetImpersonationGrants | fallback · Impersonation.View | blocked-401 | 200, 401, 403 | admin |
| `POST /api/v1/identity/impersonation/grants/{id:guid}/revoke` | RevokeImpersonationGrant | fallback · Impersonation.Revoke | blocked-401 | 200, 401, 403, 404 | admin |
| `POST /api/v1/identity/impersonation/start` | StartImpersonation | fallback · Users.Impersonate | blocked-401 | 200, 400, 401, 403, 404 | admin, dashboard |
| `PUT /api/v1/identity/mobile-device` | BindMobileDevice | explicit · limit auth | blocked-401 |  | mobile, T1 |
| `POST /api/v1/identity/mobile-session/logout` | EndMobileSession | explicit | blocked-401 |  | mobile, T1 |
| `GET /api/v1/identity/permissions` | GetCurrentUserPermissions | fallback | blocked-401 | 200, 401 | admin, dashboard, mobile, T4 |
| `GET /api/v1/identity/permissions/catalog` | GetPermissionCatalog | fallback · Roles.View | blocked-401 | 200, 401, 403 | dashboard |
| `GET /api/v1/identity/profile` | GetCurrentUserProfile | explicit | blocked-401 | 200, 401 | admin, dashboard, mobile, T13 |
| `PUT /api/v1/identity/profile` | UpdateUserProfile | explicit | blocked-401 | 200, 400, 401, 412 | admin, dashboard, T1 |
| `PUT /api/v1/identity/profile/image` | SetProfileImage | explicit | blocked-401 | 204, 400, 401 | admin, dashboard, T1 |
| `POST /api/v1/identity/register` | RegisterUser | fallback · Users.Create | blocked-401 | 201, 400, 401, 403 | admin, dashboard, T23 |
| `POST /api/v1/identity/reset-password` | ResetPassword | anonymous · limit auth | continued | 200 | admin, dashboard, T2 |
| `GET /api/v1/identity/roles` | ListRoles | fallback · Roles.View | blocked-401 | 200, 401, 403 | admin, dashboard, T6 |
| `POST /api/v1/identity/roles` | CreateOrUpdateRole | fallback · Roles.Create | blocked-401 | 200, 401, 403 | admin, dashboard, T8 |
| `DELETE /api/v1/identity/roles/{id:guid}` | DeleteRole | fallback · Roles.Delete | blocked-401 | 204, 401, 403 | admin, dashboard, T2 |
| `GET /api/v1/identity/roles/{id:guid}` | GetRole | fallback · Roles.View | blocked-401 | 200, 401, 403, 404 | admin, T1 |
| `POST /api/v1/identity/self-register` | SelfRegisterUser | anonymous · limit auth | continued | 201, 400 | T2 |
| `GET /api/v1/identity/sessions` | GetTenantSessions | fallback · Sessions.ViewAll | blocked-401 | 200, 401, 403 | dashboard, T2 |
| `GET /api/v1/identity/sessions/me` | GetMySessions | fallback · Sessions.View | blocked-401 | 200, 401, 403 | admin, dashboard, T1 |
| `POST /api/v1/identity/sessions/revoke-all` | RevokeAllSessions | fallback · Sessions.Revoke | blocked-401 | 200, 401, 403 | admin, dashboard, T1 |
| `DELETE /api/v1/identity/sessions/{sessionId:guid}` | RevokeSession | fallback · Sessions.Revoke | blocked-401 | 204, 401, 403, 404 | admin, dashboard, T2 |
| `POST /api/v1/identity/token/issue` | IssueJwtTokens | anonymous · limit auth | continued | 200, 400, 401, 403, 500 | admin, dashboard, mobile, T9 |
| `POST /api/v1/identity/token/refresh` | RefreshJwtTokens | anonymous · limit auth | continued | 200, 400, 401, 500 | admin, dashboard, mobile, T4 |
| `GET /api/v1/identity/users` | ListUsers | fallback · Users.View | blocked-401 | 200, 401, 403 | T2 |
| `GET /api/v1/identity/users/search` | SearchUsers | fallback · Users.View | blocked-401 | 200, 401, 403 | admin, dashboard, T3 |
| `DELETE /api/v1/identity/users/{id:guid}` | DeleteUser | fallback · Users.Delete | blocked-401 | 204, 401, 403 | dashboard, T2 |
| `GET /api/v1/identity/users/{id:guid}` | GetUser | fallback · Users.View | blocked-401 | 200, 401, 403, 404 | admin, dashboard, T2 |
| `PATCH /api/v1/identity/users/{id:guid}` | ToggleUserStatus | fallback · Users.Update | blocked-401 | 204, 400, 401, 403 | admin, dashboard, T2 |
| `POST /api/v1/identity/users/{id:guid}/confirm-email` | AdminConfirmEmail | fallback · Users.ConfirmEmail | blocked-401 | 204, 401, 403, 404 | dashboard |
| `POST /api/v1/identity/users/{id:guid}/resend-confirmation-email` | ResendConfirmationEmail | fallback · Users.ConfirmEmail · limit auth | blocked-401 | 204, 401, 403, 404 | dashboard |
| `GET /api/v1/identity/users/{id:guid}/roles` | GetUserRoles | fallback · Users.View | blocked-401 | 200, 401, 403, 404 | admin, dashboard, T2 |
| `POST /api/v1/identity/users/{id:guid}/roles` | AssignUserRoles | fallback · Users.ManageRoles | blocked-401 | 200, 400, 401, 403 | admin, dashboard, T3 |
| `GET /api/v1/identity/users/{userId:guid}/sessions` | GetUserSessions | fallback · Sessions.ViewAll | blocked-401 | 200, 401, 403, 404 | admin, dashboard, T2 |
| `POST /api/v1/identity/users/{userId:guid}/sessions/revoke-all` | AdminRevokeAllSessions | fallback · Sessions.RevokeAll | blocked-401 | 200, 401, 403 | admin, dashboard, T1 |
| `DELETE /api/v1/identity/users/{userId:guid}/sessions/{sessionId:guid}` | AdminRevokeSession | fallback · Sessions.RevokeAll | blocked-401 | 204, 401, 403, 404 | admin, dashboard, T1 |
| `GET /api/v1/identity/users/{userId}/groups` | GetUserGroups | fallback · Groups.View | blocked-401 | 200, 401, 403 | T1 |
| `GET /api/v1/identity/{id:guid}/permissions` | GetRolePermissions | fallback · Roles.View | blocked-401 | 200, 401, 403, 404 | admin, dashboard, T2 |
| `PUT /api/v1/identity/{id}/permissions` | UpdateRolePermissions | fallback · Roles.Update | blocked-401 | 200, 400, 401, 403, 404 | admin, dashboard, T6 |

### Multitenancy

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/tenants/` | ListTenants | fallback · Tenants.View | blocked-401 | 200, 401, 403 | admin, T1 |
| `POST /api/v1/tenants/` | CreateTenant | fallback · Tenants.Create | blocked-401 | 201, 400, 401, 403 | admin, T42 |
| `GET /api/v1/tenants/me/status` | GetMyTenantStatus | explicit | blocked-401 | 200, 401 | dashboard, T1 |
| `GET /api/v1/tenants/migrations` | GetTenantMigrations | fallback · Tenants.View | blocked-401 | 200, 401, 403 |  |
| `GET /api/v1/tenants/theme` | GetTenantTheme | fallback · Tenants.ViewTheme | blocked-401 | 200, 401, 403 | admin, dashboard, mobile |
| `PUT /api/v1/tenants/theme` | UpdateTenantTheme | fallback · Tenants.UpdateTheme | blocked-401 | 204, 400, 401, 403 | admin, dashboard |
| `POST /api/v1/tenants/theme/reset` | ResetTenantTheme | fallback · Tenants.UpdateTheme | blocked-401 | 204, 401, 403 | admin, dashboard |
| `POST /api/v1/tenants/{id}/activation` | ChangeTenantActivation | fallback · Tenants.Update | blocked-401 | 200, 400, 401, 403, 404 | admin, T3 |
| `POST /api/v1/tenants/{id}/adjust-validity` | AdjustTenantValidity | fallback · Tenants.UpgradeSubscription | blocked-401 | 200, 400, 401, 403 | admin, T3 |
| `POST /api/v1/tenants/{id}/renew` | RenewTenant | fallback · Tenants.UpgradeSubscription | blocked-401 | 200, 400, 401, 403 | admin, T1 |
| `GET /api/v1/tenants/{id}/status` | GetTenantStatus | fallback · Tenants.View | blocked-401 | 200, 401, 403, 404 | admin, T5 |
| `GET /api/v1/tenants/{tenantId}/provisioning` | GetTenantProvisioningStatus | fallback · Tenants.View | blocked-401 | 200, 401, 403, 404 | admin, T6 |
| `POST /api/v1/tenants/{tenantId}/provisioning/retry` | RetryTenantProvisioning | fallback · Tenants.Update | blocked-401 | 200, 401, 403, 404 | admin, T1 |

### Auditing

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/audits/` | GetAudits | fallback · AuditTrails.View | blocked-401 | 200, 401, 403 | admin, T4 |
| `GET /api/v1/audits/by-correlation/{correlationId}` | GetAuditsByCorrelation | fallback · AuditTrails.View | blocked-401 | 200, 401, 403 |  |
| `GET /api/v1/audits/by-trace/{traceId}` | GetAuditsByTrace | fallback · AuditTrails.View | blocked-401 | 200, 401, 403 |  |
| `GET /api/v1/audits/exceptions` | GetExceptionAudits | fallback · AuditTrails.View | blocked-401 | 200, 401, 403 | T2 |
| `GET /api/v1/audits/security` | GetSecurityAudits | fallback · AuditTrails.View | blocked-401 | 200, 401, 403 | T3 |
| `GET /api/v1/audits/summary` | GetAuditSummary | fallback · AuditTrails.View | blocked-401 | 200, 401, 403 | T2 |
| `GET /api/v1/audits/{id:guid}` | GetAuditById | fallback · AuditTrails.View | blocked-401 | 200, 401, 403, 404 | admin, dashboard, T3 |

### Files

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/files/mine` | ListMyFiles | explicit · Files.Upload | blocked-401 |  | admin, dashboard, mobile, T1 |
| `GET /api/v1/files/shared` | ListSharedFiles | explicit · Files.Upload | blocked-401 |  | admin, dashboard, T1 |
| `GET /api/v1/files/trash` | ListTrashedFiles | explicit · Files.ViewTrash | blocked-401 |  | admin, dashboard, T1 |
| `POST /api/v1/files/upload-url` | RequestFileUploadUrl | explicit · Files.Upload | blocked-401 |  | admin, dashboard, mobile, T16 |
| `DELETE /api/v1/files/{id:guid}` | DeleteFile | explicit · Files.DeleteOwn | blocked-401 |  | admin, dashboard, T4 |
| `GET /api/v1/files/{id:guid}` | GetFileMetadata | explicit | blocked-401 |  | admin, dashboard, mobile, T7 |
| `POST /api/v1/files/{id:guid}/finalize` | FinalizeFileUpload | explicit | blocked-401 |  | admin, dashboard, mobile, T14 |
| `POST /api/v1/files/{id:guid}/restore` | RestoreFile | explicit · Files.Restore | blocked-401 |  | admin, dashboard, T1 |
| `GET /api/v1/files/{id:guid}/url` | GetFileDownloadUrl | explicit | blocked-401 |  | mobile, T8 |
| `PATCH /api/v1/files/{id:guid}/visibility` | ChangeFileVisibility | explicit · Files.Upload | blocked-401 | 200, 401, 403, 404 | admin, dashboard, T2 |

### Webhooks

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/webhooks/subscriptions` | GetWebhookSubscriptions | explicit · Webhooks.View | blocked-401 | 200 | admin, T2 |
| `POST /api/v1/webhooks/subscriptions` | CreateWebhookSubscription | explicit · Webhooks.Create | blocked-401 | 201 | admin, T7 |
| `DELETE /api/v1/webhooks/subscriptions/{id:guid}` | DeleteWebhookSubscription | explicit · Webhooks.Delete | blocked-401 | 204 | admin, T3 |
| `POST /api/v1/webhooks/subscriptions/{id:guid}/test` | TestWebhookSubscription | explicit · Webhooks.Test | blocked-401 | 200 | admin, T2 |
| `GET /api/v1/webhooks/subscriptions/{subscriptionId:guid}/deliveries` | GetWebhookDeliveries | explicit · Webhooks.View | blocked-401 | 200 | admin, T1 |

### Billing

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/billing/invoices` | GetInvoices | explicit · Billing.View | blocked-401 | 200 | admin, T4 |
| `POST /api/v1/billing/invoices/generate` | GenerateInvoices | explicit · Billing.Manage | blocked-401 |  | admin, T2 |
| `GET /api/v1/billing/invoices/me` | GetMyInvoices | explicit | blocked-401 | 200 | T1 |
| `GET /api/v1/billing/invoices/{invoiceId:guid}` | GetInvoiceById | explicit · Billing.View | blocked-401 | 200 | admin, dashboard, T2 |
| `POST /api/v1/billing/invoices/{invoiceId:guid}/issue` | IssueInvoice | explicit · Billing.Manage | blocked-401 |  | admin, T1 |
| `POST /api/v1/billing/invoices/{invoiceId:guid}/pay` | MarkInvoicePaid | explicit · Billing.Manage | blocked-401 |  | admin, T1 |
| `GET /api/v1/billing/invoices/{invoiceId:guid}/pdf` | GetInvoicePdf | explicit · Billing.View | blocked-401 | 200, 404 | admin, dashboard, T1 |
| `POST /api/v1/billing/invoices/{invoiceId:guid}/void` | VoidInvoice | explicit · Billing.Manage | blocked-401 |  | admin, T2 |
| `GET /api/v1/billing/plans` | GetBillingPlans | explicit · Billing.View | blocked-401 | 200 | admin, T2 |
| `POST /api/v1/billing/plans` | CreateBillingPlan | explicit · Billing.Manage | blocked-401 |  | admin, T11 |
| `PUT /api/v1/billing/plans/{planId:guid}` | UpdateBillingPlan | explicit · Billing.Manage | blocked-401 |  | admin, T2 |
| `GET /api/v1/billing/subscriptions` | GetSubscription | explicit · Billing.View | blocked-401 | 200 | T4 |
| `POST /api/v1/billing/subscriptions` | AssignSubscription | explicit · Billing.Manage | blocked-401 |  | admin, T3 |
| `GET /api/v1/billing/subscriptions/me` | GetMySubscription | explicit | blocked-401 | 200 | dashboard, T1 |
| `GET /api/v1/billing/usage` | GetUsageSnapshots | explicit · Billing.View | blocked-401 | 200 | T2 |
| `POST /api/v1/billing/usage/snapshots/capture` | CaptureUsageSnapshots | explicit · Billing.Manage | blocked-401 | 200, 400, 401, 403 | T2 |
| `GET /api/v1/billing/wallet/me` | GetMyWallet | explicit · Billing.View | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/billing/wallet/topup-requests` | GetTopupRequests | explicit · Billing.View | blocked-401 | 200 | admin, T1 |
| `POST /api/v1/billing/wallet/topup-requests` | CreateTopupRequest | explicit · Billing.View | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/billing/wallet/topup-requests/me` | GetMyTopupRequests | explicit · Billing.View | blocked-401 | 200 | T1 |
| `POST /api/v1/billing/wallet/topup-requests/{id:guid}/approve` | ApproveTopupRequest | explicit · Billing.Manage | blocked-401 |  | admin, T1 |
| `POST /api/v1/billing/wallet/topup-requests/{id:guid}/reject` | RejectTopupRequest | explicit · Billing.Manage | blocked-401 |  | admin, T1 |

### Catalog

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/catalog/brands` | SearchBrands | explicit · Catalog.Brands.View | blocked-401 | 200 | dashboard, T1 |
| `POST /api/v1/catalog/brands` | CreateBrand | explicit · Catalog.Brands.Create | blocked-401 |  | dashboard, T7 |
| `GET /api/v1/catalog/brands/trash` | ListTrashedBrands | explicit · Catalog.Brands.Restore | blocked-401 |  | dashboard, T1 |
| `DELETE /api/v1/catalog/brands/{brandId:guid}` | DeleteBrand | explicit · Catalog.Brands.Delete | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/catalog/brands/{brandId:guid}` | GetBrandById | explicit · Catalog.Brands.View | blocked-401 | 200 | dashboard, T1 |
| `PUT /api/v1/catalog/brands/{brandId:guid}` | UpdateBrand | explicit · Catalog.Brands.Update | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/catalog/brands/{brandId:guid}/restore` | RestoreBrand | explicit · Catalog.Brands.Restore | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/catalog/categories` | SearchCategories | explicit · Catalog.Categories.View | blocked-401 | 200 | dashboard, T1 |
| `POST /api/v1/catalog/categories` | CreateCategory | explicit · Catalog.Categories.Create | blocked-401 |  | dashboard, T7 |
| `GET /api/v1/catalog/categories/trash` | ListTrashedCategories | explicit · Catalog.Categories.Restore | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/catalog/categories/tree` | GetCategoryTree | explicit · Catalog.Categories.View | blocked-401 | 200 | dashboard, T1 |
| `DELETE /api/v1/catalog/categories/{categoryId:guid}` | DeleteCategory | explicit · Catalog.Categories.Delete | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/catalog/categories/{categoryId:guid}` | GetCategoryById | explicit · Catalog.Categories.View | blocked-401 | 200 | dashboard, T1 |
| `PUT /api/v1/catalog/categories/{categoryId:guid}` | UpdateCategory | explicit · Catalog.Categories.Update | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/catalog/categories/{categoryId:guid}/restore` | RestoreCategory | explicit · Catalog.Categories.Restore | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/catalog/products` | SearchProducts | explicit · Catalog.Products.View | blocked-401 | 200 | dashboard, T2 |
| `POST /api/v1/catalog/products` | CreateProduct | explicit · Catalog.Products.Create | blocked-401 |  | dashboard, T6 |
| `GET /api/v1/catalog/products/trash` | ListTrashedProducts | explicit · Catalog.Products.Restore | blocked-401 |  | dashboard, T1 |
| `DELETE /api/v1/catalog/products/{productId:guid}` | DeleteProduct | explicit · Catalog.Products.Delete | blocked-401 |  | dashboard, T2 |
| `GET /api/v1/catalog/products/{productId:guid}` | GetProductById | explicit · Catalog.Products.View | blocked-401 | 200 | dashboard, T5 |
| `PUT /api/v1/catalog/products/{productId:guid}` | UpdateProduct | explicit · Catalog.Products.Update | blocked-401 |  | dashboard, T2 |
| `POST /api/v1/catalog/products/{productId:guid}/images` | AddProductImage | explicit · Catalog.Products.Update | blocked-401 | 200, 404 | dashboard, T2 |
| `PUT /api/v1/catalog/products/{productId:guid}/images/order` | ReorderProductImages | explicit · Catalog.Products.Update | blocked-401 | 204, 404 | T1 |
| `DELETE /api/v1/catalog/products/{productId:guid}/images/{imageId:guid}` | RemoveProductImage | explicit · Catalog.Products.Update | blocked-401 | 204, 404 | dashboard, T1 |
| `PUT /api/v1/catalog/products/{productId:guid}/images/{imageId:guid}/thumbnail` | SetProductThumbnail | explicit · Catalog.Products.Update | blocked-401 | 204, 404 | dashboard, T1 |
| `PATCH /api/v1/catalog/products/{productId:guid}/price` | ChangeProductPrice | explicit · Catalog.Products.Update | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/catalog/products/{productId:guid}/restore` | RestoreProduct | explicit · Catalog.Products.Restore | blocked-401 |  | dashboard, T1 |
| `PATCH /api/v1/catalog/products/{productId:guid}/stock` | AdjustProductStock | explicit · Catalog.Products.AdjustStock | blocked-401 |  | dashboard, T1 |

### Tickets

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/tickets` | SearchTickets | explicit · Tickets.View | blocked-401 |  | dashboard, T3 |
| `POST /api/v1/tickets` | CreateTicket | explicit · Tickets.Create | blocked-401 |  | dashboard, T5 |
| `GET /api/v1/tickets/sla/metrics` | GetSlaMetrics | explicit · Tickets.View | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/tickets/sla/policies` | ListSlaPolicies | explicit · Tickets.ManageSla | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/tickets/sla/policies` | CreateSlaPolicyVersion | explicit · Tickets.ManageSla | blocked-401 |  | dashboard |
| `GET /api/v1/tickets/sla/units` | ListSlaUnits | explicit · Tickets.ManageSla | blocked-401 |  | dashboard |
| `GET /api/v1/tickets/trash` | ListTrashedTickets | explicit · Tickets.Restore | blocked-401 |  | dashboard, T1 |
| `DELETE /api/v1/tickets/{ticketId:guid}` | DeleteTicket | explicit · Tickets.Delete | blocked-401 |  | T2 |
| `GET /api/v1/tickets/{ticketId:guid}` | GetTicketById | explicit · Tickets.View | blocked-401 |  | dashboard, T6 |
| `PUT /api/v1/tickets/{ticketId:guid}` | UpdateTicket | explicit · Tickets.Update | blocked-401 |  | T2 |
| `POST /api/v1/tickets/{ticketId:guid}/assign` | AssignTicket | explicit · Tickets.Assign | blocked-401 |  | dashboard, T4 |
| `POST /api/v1/tickets/{ticketId:guid}/close` | CloseTicket | explicit · Tickets.Close | blocked-401 |  | T1 |
| `GET /api/v1/tickets/{ticketId:guid}/comments` | ListTicketComments | explicit · Tickets.View | blocked-401 |  | dashboard, T3 |
| `POST /api/v1/tickets/{ticketId:guid}/comments` | AddTicketComment | explicit · Tickets.Comment | blocked-401 |  | dashboard, T4 |
| `POST /api/v1/tickets/{ticketId:guid}/reopen` | ReopenTicket | explicit · Tickets.Reopen | blocked-401 |  | dashboard, T3 |
| `POST /api/v1/tickets/{ticketId:guid}/resolve` | ResolveTicket | explicit · Tickets.Resolve | blocked-401 |  | dashboard, T4 |
| `POST /api/v1/tickets/{ticketId:guid}/restore` | RestoreTicket | explicit · Tickets.Restore | blocked-401 |  | dashboard, T2 |
| `GET /api/v1/tickets/{ticketId:guid}/sla/history` | GetSlaHistory | explicit · Tickets.View | blocked-401 |  | dashboard, T1 |

### Notifications

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/notifications/` | ListNotifications | explicit · Notifications.Inbox.View | blocked-401 |  | mobile, T2 |
| `POST /api/v1/notifications/read-all` | MarkAllNotificationsRead | explicit · Notifications.Inbox.MarkRead | blocked-401 |  | admin, dashboard, T1 |
| `GET /api/v1/notifications/unread-count` | GetUnreadNotificationCount | explicit · Notifications.Inbox.View | blocked-401 |  | admin, dashboard, T1 |
| `POST /api/v1/notifications/{id:guid}/read` | MarkNotificationRead | explicit · Notifications.Inbox.MarkRead | blocked-401 |  | admin, dashboard, mobile, T1 |

### Chat

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/chat/channels` | ListMyChannels | explicit · Chat.Channels.View | blocked-401 |  | mobile, T2 |
| `POST /api/v1/chat/channels` | CreateChannel | explicit · Chat.Channels.Create | blocked-401 |  | dashboard, T12 |
| `GET /api/v1/chat/channels/discover` | DiscoverChannels | explicit · Chat.Channels.View | blocked-401 |  | T2 |
| `DELETE /api/v1/chat/channels/{id:guid}` | ArchiveChannel | explicit · Chat.Channels.Create | blocked-401 |  | dashboard, T2 |
| `GET /api/v1/chat/channels/{id:guid}` | GetChannelById | explicit · Chat.Channels.View | blocked-401 |  | dashboard, T3 |
| `PUT /api/v1/chat/channels/{id:guid}` | UpdateChannel | explicit · Chat.Channels.Create | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/chat/channels/{id:guid}/members` | AddChannelMembers | explicit · Chat.Channels.View | blocked-401 |  | dashboard, T6 |
| `DELETE /api/v1/chat/channels/{id:guid}/members/{userId}` | RemoveChannelMember | explicit · Chat.Channels.View | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/chat/channels/{id:guid}/messages` | ListChannelMessages | explicit · Chat.Channels.View | blocked-401 |  | T5 |
| `POST /api/v1/chat/channels/{id:guid}/messages` | SendMessage | explicit · Chat.Messages.Send | blocked-401 |  | dashboard, T9 |
| `GET /api/v1/chat/channels/{id:guid}/pinned` | ListPinnedMessages | explicit · Chat.Channels.View | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/chat/channels/{id:guid}/read` | MarkChannelRead | explicit · Chat.Channels.View | blocked-401 |  | dashboard, T2 |
| `POST /api/v1/chat/channels/{id:guid}/restore` | RestoreChannel | explicit · Chat.Channels.ManageAll | blocked-401 |  | T2 |
| `POST /api/v1/chat/dms` | FindOrCreateDm | explicit · Chat.Channels.Create | blocked-401 |  | dashboard, mobile, T1 |
| `DELETE /api/v1/chat/messages/{id:guid}` | DeleteMessage | explicit · Chat.Messages.DeleteOwn | blocked-401 |  | dashboard, T4 |
| `PUT /api/v1/chat/messages/{id:guid}` | UpdateMessage | explicit · Chat.Messages.EditOwn | blocked-401 |  | dashboard, T2 |
| `DELETE /api/v1/chat/messages/{id:guid}/pin` | UnpinMessage | explicit · Chat.Messages.Send | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/chat/messages/{id:guid}/pin` | PinMessage | explicit · Chat.Messages.Send | blocked-401 |  | dashboard, T1 |
| `POST /api/v1/chat/messages/{id:guid}/reactions` | AddReaction | explicit · Chat.Messages.Send | blocked-401 |  | dashboard, T1 |
| `DELETE /api/v1/chat/messages/{id:guid}/reactions/{emoji}` | RemoveReaction | explicit · Chat.Messages.Send | blocked-401 |  | dashboard |
| `GET /api/v1/chat/messages/{id:guid}/replies` | ListMessageReplies | explicit · Chat.Channels.View | blocked-401 |  | T1 |
| `GET /api/v1/chat/search` | SearchMessages | explicit · Chat.Channels.View | blocked-401 |  | dashboard, T1 |

### Organizations

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/organizations/capabilities` | GetOrganizationCapabilities | explicit · Organizations.View | blocked-401 |  |  |
| `GET /api/v1/organizations/types` | ListUnitTypes | explicit · Organizations.View | blocked-401 |  |  |
| `POST /api/v1/organizations/types` | SetUnitType | explicit · Organizations.ManageHierarchy | blocked-401 |  |  |
| `GET /api/v1/organizations/units` | SearchUnits | explicit · Organizations.View | blocked-401 |  | T1 |
| `POST /api/v1/organizations/units` | CreateUnit | explicit · Organizations.ManageHierarchy | blocked-401 |  |  |
| `GET /api/v1/organizations/units/tree` | GetUnitTree | explicit · Organizations.View | blocked-401 |  |  |
| `GET /api/v1/organizations/units/{id:guid}` | GetUnit | explicit · Organizations.View | blocked-401 |  | T1 |
| `PUT /api/v1/organizations/units/{id:guid}` | UpdateUnit | explicit · Organizations.ManageHierarchy | blocked-401 |  | T1 |
| `PUT /api/v1/organizations/units/{id:guid}/activity` | SetUnitActivity | explicit · Organizations.ManageHierarchy | blocked-401 |  | T1 |
| `GET /api/v1/organizations/units/{id:guid}/grants` | GetScopeGrants | explicit · Organizations.ManageGrants | blocked-401 |  |  |
| `POST /api/v1/organizations/units/{id:guid}/grants` | AddScopeGrant | explicit · Organizations.ManageGrants | blocked-401 |  | T1 |
| `POST /api/v1/organizations/units/{id:guid}/grants/{recordId:guid}/revoke` | RevokeScopeGrant | explicit · Organizations.ManageGrants | blocked-401 |  | T2 |
| `GET /api/v1/organizations/units/{id:guid}/history` | GetUnitHistory | explicit · Organizations.View | blocked-401 |  | T1 |
| `GET /api/v1/organizations/units/{id:guid}/memberships` | GetMemberships | explicit · Organizations.ManageMembers | blocked-401 |  | T1 |
| `POST /api/v1/organizations/units/{id:guid}/memberships` | AddMembership | explicit · Organizations.ManageMembers | blocked-401 |  | T1 |
| `POST /api/v1/organizations/units/{id:guid}/memberships/{recordId:guid}/end` | EndMembership | explicit · Organizations.ManageMembers | blocked-401 |  | T2 |
| `PUT /api/v1/organizations/units/{id:guid}/parent` | SetUnitParent | explicit · Organizations.ManageHierarchy | blocked-401 |  | T1 |

### Workflows

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/workflows/definitions` | ListWorkflowDefinitions | explicit | blocked-401 |  | T1 |
| `POST /api/v1/workflows/definitions` | CreateWorkflowVersion | explicit · Workflows.ManageDefinitions | blocked-401 |  |  |
| `POST /api/v1/workflows/definitions/activate` | SetActiveWorkflowVersion | explicit · Workflows.ManageDefinitions | blocked-401 |  |  |
| `GET /api/v1/workflows/delegations` | ListWorkflowDelegations | explicit | blocked-401 |  |  |
| `POST /api/v1/workflows/delegations` | CreateWorkflowDelegation | explicit · Workflows.Delegate | blocked-401 |  | T1 |
| `POST /api/v1/workflows/delegations/revoke` | DeleteWorkflowDelegation | explicit · Workflows.Delegate | blocked-401 |  | T1 |
| `GET /api/v1/workflows/requests` | ListMyWorkflowRequests | explicit | blocked-401 |  |  |
| `POST /api/v1/workflows/requests` | CreateWorkflowRequest | explicit · Workflows.Request | blocked-401 |  | T1 |
| `POST /api/v1/workflows/requests/act` | SetWorkflowDecision | explicit | blocked-401 |  | T1 |
| `POST /api/v1/workflows/requests/attachments` | AddWorkflowFile | explicit · Workflows.Request | blocked-401 |  |  |
| `GET /api/v1/workflows/requests/{id:guid}` | GetWorkflowRequest | explicit | blocked-401 |  | T1 |
| `GET /api/v1/workflows/tasks` | ListWorkflowTasks | explicit | blocked-401 |  | T1 |
| `GET /api/v1/workflows/units` | ListWorkflowUnits | explicit | blocked-401 |  |  |

### Reporting

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `GET /api/v1/reports/` | ListReports | explicit · Reporting.View | blocked-401 |  | dashboard |
| `POST /api/v1/reports/{id}/export/{format}` | ExportReport | explicit · Reporting.View | blocked-401 |  | dashboard |
| `POST /api/v1/reports/{id}/preview` | PreviewReport | explicit · Reporting.View | blocked-401 |  | dashboard |
| `GET /api/v1/reports/{id}/units` | ListReportUnits | explicit · Reporting.View | blocked-401 |  | dashboard |

### Platform

| Method and route | Name | Policy and permissions | Anonymous | Declared responses | Possible references |
| --- | --- | --- | --- | --- | --- |
| `– /api/v1/realtime/hub` |  | explicit | blocked-401 |  |  |
| `– /api/v1/realtime/hub/negotiate` |  | explicit | blocked-401 |  |  |
| `GET /api/v1/realtime/presence` | GetPresence | explicit | blocked-401 |  | dashboard, T1 |
| `GET /api/v1/sse/stream` | SseStream | anonymous | continued |  |  |
| `POST /api/v1/sse/token` | SseToken | explicit | blocked-401 |  | dashboard |
| `GET /health/live` | Liveness | anonymous · limiter off | continued | 200 | T3 |
| `GET /health/ready` | Readiness | anonymous · limiter off | continued | 200, 503 | T2 |
| `GET /openapi/{documentName}.json` |  | fallback | continued |  |  |
| `GET /scalar/favicon.svg` |  | anonymous | continued |  |  |
| `GET /scalar/scalar.aspnetcore.js` |  | anonymous | continued |  |  |
| `GET /scalar/scalar.js` |  | anonymous | continued |  |  |
| `GET /scalar/{documentName?}` |  | fallback | continued |  |  |

## Web and mobile navigation

TypeScript 6.0.3 parsed the router declarations and mobile section dictionary. Index rows share their layout URL. A React route guard is a client-side control. The API must enforce all permissions independently.

| App | URL | Screen or redirect | Client route guard |
| --- | --- | --- | --- |
| admin | `/login` | LoginPage |  |
| admin | `/forgot-password` | ForgotPasswordPage |  |
| admin | `/reset-password` | ResetPasswordPage |  |
| admin | `/confirm-email` | ConfirmEmailPage |  |
| admin | `/` (index) | DashboardPage | ProtectedRoute |
| admin | `/tenants` | TenantsListPage | ProtectedRoute · MultitenancyPermissions.Tenants.View |
| admin | `/tenants/new` |  → /tenants | ProtectedRoute |
| admin | `/tenants/:id` | TenantDetailPage | ProtectedRoute · MultitenancyPermissions.Tenants.View |
| admin | `/users` | UsersListPage | ProtectedRoute · IdentityPermissions.Users.View |
| admin | `/users/new` |  → /users | ProtectedRoute |
| admin | `/users/:id` | UserDetailPage | ProtectedRoute · IdentityPermissions.Users.View |
| admin | `/roles` | RolesListPage | ProtectedRoute · IdentityPermissions.Roles.View |
| admin | `/roles/new` |  → /roles | ProtectedRoute |
| admin | `/roles/:id` | RoleDetailPage | ProtectedRoute · IdentityPermissions.Roles.View |
| admin | `/billing` | BillingLayout | ProtectedRoute · BillingPermissions.View |
| admin | `/billing` (index) |  → /billing/invoices | ProtectedRoute · BillingPermissions.View |
| admin | `/billing/plans` | PlansListPage | ProtectedRoute · BillingPermissions.View |
| admin | `/billing/invoices` | InvoicesListPage | ProtectedRoute · BillingPermissions.View |
| admin | `/billing/invoices/:invoiceId` | InvoiceDetailPage | ProtectedRoute · BillingPermissions.View |
| admin | `/billing/topups` | TopupsListPage | ProtectedRoute · BillingPermissions.View |
| admin | `/impersonation` | ImpersonationListPage | ProtectedRoute · IdentityPermissions.Impersonation.View |
| admin | `/audits` | AuditsListPage | ProtectedRoute · AuditingPermissions.AuditTrails.View |
| admin | `/audits/:id` |  → /audits | ProtectedRoute |
| admin | `/webhooks` | WebhooksListPage | ProtectedRoute · WebhooksPermissions.Subscriptions.View |
| admin | `/webhooks/:id` | WebhookDetailPage | ProtectedRoute · WebhooksPermissions.Subscriptions.View |
| admin | `/notifications` | NotificationsInboxPage | ProtectedRoute |
| admin | `/health` | HealthPage | ProtectedRoute |
| admin | `/settings` | SettingsLayout | ProtectedRoute |
| admin | `/settings` (index) |  → /settings/profile | ProtectedRoute |
| admin | `/settings/profile` | ProfileSettings | ProtectedRoute |
| admin | `/settings/security` | SecuritySettings | ProtectedRoute |
| admin | `/settings/sessions` | SessionsSettings | ProtectedRoute |
| admin | `/settings/appearance` | AppearanceSettings | ProtectedRoute |
| admin | `/*` | NotFoundPage |  |
| dashboard | `/login` | LoginPage |  |
| dashboard | `/forgot-password` | ForgotPasswordPage |  |
| dashboard | `/reset-password` | ResetPasswordPage |  |
| dashboard | `/confirm-email` | ConfirmEmailPage |  |
| dashboard | `/tenant-deactivated` | TenantDeactivatedPage |  |
| dashboard | `/impersonation-ended` | ImpersonationEndedPage |  |
| dashboard | `/` (index) | OverviewPage | ProtectedRoute |
| dashboard | `/activity` | ActivityPage | ProtectedRoute |
| dashboard | `/subscription` | SubscriptionPage | ProtectedRoute |
| dashboard | `/wallet` | WalletPage | ProtectedRoute |
| dashboard | `/invoices` | InvoicesPage | ProtectedRoute |
| dashboard | `/invoices/:id` | InvoiceDetailPage | ProtectedRoute |
| dashboard | `/system/health` | HealthPage | ProtectedRoute |
| dashboard | `/system/audits` | AuditsPage | ProtectedRoute |
| dashboard | `/system/trash` | TrashPage | ProtectedRoute |
| dashboard | `/system/sessions` | SessionsPage | ProtectedRoute |
| dashboard | `/files` | MyFilesPage | ProtectedRoute |
| dashboard | `/chat` | ChatPage | ProtectedRoute |
| dashboard | `/chat/:channelId` | ChatPage | ProtectedRoute |
| dashboard | `/reports` | ReportsPage | ProtectedRoute |
| dashboard | `/tickets` | TicketsPage | ProtectedRoute |
| dashboard | `/tickets/:ticketId` | TicketDetailPage | ProtectedRoute |
| dashboard | `/identity` |  → /identity/users | ProtectedRoute |
| dashboard | `/identity/users` | UsersPage | ProtectedRoute |
| dashboard | `/identity/users/:userId` | UserDetailPage | ProtectedRoute |
| dashboard | `/identity/roles` | RolesPage | ProtectedRoute |
| dashboard | `/identity/roles/:roleId` | RoleDetailPage | ProtectedRoute |
| dashboard | `/identity/groups` | GroupsPage | ProtectedRoute |
| dashboard | `/identity/groups/:groupId` | GroupDetailPage | ProtectedRoute |
| dashboard | `/catalog` |  → /catalog/brands | ProtectedRoute |
| dashboard | `/catalog/brands` | BrandsPage | ProtectedRoute |
| dashboard | `/workflows/:section/:id?` | WorkflowsPage | ProtectedRoute |
| dashboard | `/organizations` | OrganizationsPage | ProtectedRoute |
| dashboard | `/organizations/types` | OrganizationsPage | ProtectedRoute |
| dashboard | `/organizations/units/:unitId/:section?` | OrganizationsPage | ProtectedRoute |
| dashboard | `/catalog/categories` | CategoriesPage | ProtectedRoute |
| dashboard | `/catalog/products` | ProductsPage | ProtectedRoute |
| dashboard | `/catalog/products/:productId` | ProductDetailPage | ProtectedRoute |
| dashboard | `/settings` | SettingsLayout | ProtectedRoute |
| dashboard | `/settings` (index) |  → profile | ProtectedRoute |
| dashboard | `/settings/profile` | ProfileSettings | ProtectedRoute |
| dashboard | `/settings/security` | SecuritySettings | ProtectedRoute |
| dashboard | `/settings/appearance` | AppearanceSettings | ProtectedRoute |
| dashboard | `/settings/branding` | BrandingSettings | ProtectedRoute |
| dashboard | `/settings/notifications` | NotificationsSettings | ProtectedRoute |
| dashboard | `/settings/api-keys` | ApiKeysSettings | ProtectedRoute |
| dashboard | `/*` | NotFoundPage |  |
| mobile | `/section/tickets` | Tickets |  |
| mobile | `/section/ticket` | Ticket |  |
| mobile | `/section/chat` | Chats |  |
| mobile | `/section/conversation` | Conversation |  |
| mobile | `/section/inbox` | Inbox |  |
| mobile | `/section/files` | Files |  |
| mobile | `/section/account` | Account |  |

Across the three clients the scan recognized 280 candidate helper calls. 29 paths and 9 HTTP verbs require manual resolution. The scan indexes keys in 102 translation catalogs. It does not verify visual RTL, translation accuracy, notification delivery, storage permissions or accessibility.

Mobile permission references include `Chat.Channels.Create`, `Chat.Channels.View`, `Chat.Messages.Send`, `Files.Upload`, `Notifications.Inbox.MarkRead`, `Notifications.Inbox.View`, `Tickets.Assign`, `Tickets.Comment`, `Tickets.Create`, `Tickets.Update`, `Tickets.View`, `Users.View`.

## CLI and source template

Strict CLI option parsing is required. Execute each command's non-publishing checks separately. The update path must be isolated from the user's installed tools.

| Command | Arguments | Options |
| --- | --- | --- |
| `g new` | [name] | -o\|--output, --no-aspire, --no-frontend, --mobile, --skip-install, --non-interactive, --git, --dry-run |
| `g run` | [path] | --dry-run |
| `g doctor` |  |  |
| `g info` |  |  |
| `g update` |  |  |

Template `GhaylStack.NET.StarterKit` has aliases `ghaylstack`, `ghayl`.

| Parameter | Type | Default |
| --- | --- | --- |
| `agents` | bool | `true` |
| `aspire` | bool | `true` |
| `mobile` | bool | `false` |
| `frontend` | bool | `true` |
| `skipRestore` | bool | `false` |
| `includeTools` | bool | `false` |
| `contactEmail` | string | `noreply@example.com` |
| `contactUrl` | string | `https://example.com` |
| `mailFrom` | string | `noreply@example.com` |

## Test inventory

These counts come from source declarations. Use framework test reports to determine executed cases, skips, failures and coverage.

| Project | Detected methods |
| --- | ---: |
| Architecture.Tests | 59 |
| Auditing.Tests | 63 |
| Billing.Tests | 109 |
| Caching.Tests | 22 |
| Catalog.Tests | 63 |
| Chat.Tests | 38 |
| Files.Tests | 35 |
| Framework.Tests | 328 |
| Generic.Tests | 38 |
| Identity.Tests | 298 |
| Integration.Middleware.Tests | 7 |
| Integration.Tests | 849 |
| Multitenancy.Tests | 86 |
| Notifications.Tests | 8 |
| Organizations.Tests | 3 |
| Tickets.Tests | 4 |
| Webhooks.Tests | 56 |
| Workflows.Tests | 2 |

The source inventory also lists 116 client test-related files and 59 PostgreSQL migration source files excluding snapshots and designers. No migration or rollback runs as part of this inventory.
