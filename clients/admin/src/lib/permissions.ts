export type PermissionEntry = {
    name: string;
    description: string;
    root?: boolean;
    basic?: boolean;
};
export type PermissionGroup = {
    key: string;
    category: string;
    blurb: string;
    entries: PermissionEntry[];
};

function rights<const M extends string, const T extends string[]>(module: M, ...items: T) {
  return Object.freeze(Object.fromEntries(items.map(item => [item, "Permissions." + module + "." + item]))) as {
    readonly [K in T[number]]: `Permissions.${M}.${K}`
  }
}

export const IdentityPermissions = Object.freeze({
  Users: rights("Users", "Create", "Delete", "Export", "Impersonate", "ManageRoles", "Search", "Update", "View"),
  UserRoles: rights("UserRoles", "Update", "View"),
  Roles: rights("Roles", "Create", "Delete", "Update", "View"),
  RoleClaims: rights("RoleClaims", "Update", "View"),
  Sessions: rights("Sessions", "Revoke", "RevokeAll", "View", "ViewAll"),
  Impersonation: rights("Impersonation", "Revoke", "View"),
})
export const MultitenancyPermissions = Object.freeze({ Tenants: rights("Tenants", "Create", "Update", "UpgradeSubscription", "View", "ViewTheme", "UpdateTheme") })
export const BillingPermissions = rights("Billing", "Manage", "View")
export const AuditingPermissions = Object.freeze({ AuditTrails: rights("AuditTrails", "View", "ViewCrossTenant") })
export const WebhooksPermissions = Object.freeze({ Subscriptions: rights("Webhooks", "Create", "Delete", "Test", "View") })

export const InboxPermissions = rights("Notifications.Inbox", "View", "MarkRead")
export const FilePermissions = rights("Files", "Upload")

const { Users, UserRoles, Roles, RoleClaims, Sessions, Impersonation } = IdentityPermissions
const root = new Set<string>([
  ...Object.values(MultitenancyPermissions.Tenants), ...Object.values(Impersonation),
  Users.Impersonate, AuditingPermissions.AuditTrails.ViewCrossTenant, BillingPermissions.Manage,
])
const basic = new Set<string>([Sessions.View, Sessions.Revoke])

function group(key: string, ...collections: Record<string, string>[]): PermissionGroup {
  return {
    key, category: "perm.group." + key, blurb: "perm.blurb." + key,
    entries: collections.flatMap(collection => Object.values(collection).map(name => ({
      name, description: "perm.entry." + name, basic: basic.has(name), root: root.has(name),
    }))),
  }
}

export const PERMISSION_CATALOG: readonly PermissionGroup[] = [
  group("tenants", MultitenancyPermissions.Tenants),
  group("users", Users, UserRoles),
  group("roles", Roles, RoleClaims),
  group("sessions", Sessions),
  group("billing", BillingPermissions),
  group("audits", AuditingPermissions.AuditTrails),
  group("impersonation", Impersonation),
  group("webhooks", WebhooksPermissions.Subscriptions),
]

export const ALL_PERMISSION_NAMES: readonly string[] = PERMISSION_CATALOG.flatMap(g => g.entries.map(entry => entry.name))
