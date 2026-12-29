import {
  Activity, Building2, ChartNoAxesCombined, CircleUserRound, Fingerprint, Gauge, HardDrive,
  ReceiptText, Settings, ShieldCheck, Users, Webhook, type LucideIcon,
} from "lucide-react"
import type { ParseKeys } from "i18next"
import {
  AuditingPermissions, BillingPermissions, IdentityPermissions, MultitenancyPermissions, WebhooksPermissions,
} from "@/lib/permissions"

export type NavSpec = {
    to: string;
    label: ParseKeys<"nav">;
    icon: LucideIcon;
    perms?: readonly string[];
};
export type NavSection = {
    id: string;
    caption: ParseKeys<"nav">;
    icon: LucideIcon;
    items: NavSpec[];
};

export const topNavTop: NavSpec[] = [{ label: "overview", icon: Gauge, to: "/" }]
export const topNavBottom: NavSpec[] = [
  { label: "health", icon: Activity, to: "/health" },
  { label: "settings", icon: Settings, to: "/settings" },
]

export const sections: NavSection[] = [
  { id: "identity", caption: "identity", icon: Fingerprint, items: [
    { label: "tenants", to: "/tenants", icon: Building2, perms: [MultitenancyPermissions.Tenants.View] },
    { label: "users", to: "/users", icon: Users, perms: [IdentityPermissions.Users.View] },
    { label: "roles", to: "/roles", icon: ShieldCheck, perms: [IdentityPermissions.Roles.View] },
    { label: "impersonation", to: "/impersonation", icon: CircleUserRound, perms: [IdentityPermissions.Impersonation.View] },
  ] },
  { id: "operations", caption: "operations", icon: HardDrive, items: [
    { label: "billing", to: "/billing", icon: ReceiptText, perms: [BillingPermissions.View] },
    { label: "audits", to: "/audits", icon: ChartNoAxesCombined, perms: [AuditingPermissions.AuditTrails.View] },
    { label: "webhooks", to: "/webhooks", icon: Webhook, perms: [WebhooksPermissions.Subscriptions.View] },
  ] },
]

export function isNavItemActive(item: NavSpec, pathname: string) {
  return pathname === item.to || (item.to !== "/" && pathname.startsWith(item.to + "/"))
}

export function findSectionForPath(pathname: string) {
  return sections.find(section => section.items.some(item => isNavItemActive(item, pathname)))?.id ?? null
}

export function filterNavSpec(items: NavSpec[], granted: readonly string[]) {
  return items.filter(item => !item.perms || item.perms.every(name => granted.includes(name)))
}
