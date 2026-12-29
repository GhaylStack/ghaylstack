import type { ComponentType } from "react"
import { createBrowserRouter, Navigate, type RouteObject } from "react-router-dom"
import {
  AuditingPermissions, BillingPermissions, IdentityPermissions, MultitenancyPermissions, WebhooksPermissions,
} from "@/lib/permissions"
import { ProtectedRoute } from "@/auth/protected-route"
import { RouteGuard } from "@/auth/route-guard"
import { AppShell } from "@/components/layout/app-shell"
import { RouteError } from "@/components/route-error"
import { LoadingRow } from "@/components/list"
import { loadNamespaces, type LazyNamespace } from "@/i18n"
import { DashboardPage } from "@/pages/dashboard"
import { LoginPage } from "@/pages/login"
import { NotFoundPage } from "@/pages/not-found"

function screen(path: string, namespaces: LazyNamespace[], load: () => Promise<ComponentType>, ...perms: string[]) {
  return {
    path,
    lazy: async () => {
      const [Page] = await Promise.all([load(), loadNamespaces(namespaces)])
      function Screen() {
        return <RouteGuard perms={perms}><Page /></RouteGuard>
      }
      return { Component: Screen }
    },
  }
}

const privateRoutes: RouteObject[] = [
  { index: true, Component: DashboardPage },
  screen("health", ["health"], () => import("@/pages/health/page").then(m => m.HealthPage)),
  screen("notifications", [], () => import("@/pages/notifications/inbox").then(m => m.NotificationsInboxPage)),
  {
    ...screen("settings", ["settings"], () => import("@/pages/settings/layout").then(m => m.SettingsLayout)),
    children: [
      { index: true, element: <Navigate to="/settings/profile" replace /> },
      screen("profile", ["settings"], () => import("@/pages/settings/profile").then(m => m.ProfileSettings)),
      screen("security", ["settings"], () => import("@/pages/settings/security").then(m => m.SecuritySettings)),
      screen("sessions", ["settings", "sessions"], () => import("@/pages/settings/sessions").then(m => m.SessionsSettings)),
      screen("appearance", ["settings"], () => import("@/pages/settings/appearance").then(m => m.AppearanceSettings)),
    ],
  },
  screen("users", ["users"], () => import("@/pages/users/list").then(m => m.UsersListPage), IdentityPermissions.Users.View),
  screen("users/new", ["users"], () => import("@/pages/users/create").then(m => m.CreateUserPage), IdentityPermissions.Users.View),
  screen("users/:id", ["users", "sessions"], () => import("@/pages/users/detail").then(m => m.UserDetailPage), IdentityPermissions.Users.View),
  screen("roles", ["roles"], () => import("@/pages/roles/list").then(m => m.RolesListPage), IdentityPermissions.Roles.View),
  screen("roles/new", ["roles"], () => import("@/pages/roles/create").then(m => m.CreateRolePage), IdentityPermissions.Roles.View),
  screen("roles/:id", ["roles"], () => import("@/pages/roles/detail").then(m => m.RoleDetailPage), IdentityPermissions.Roles.View),
  screen("impersonation", ["impersonation"], () => import("@/pages/impersonation/list").then(m => m.ImpersonationListPage), IdentityPermissions.Impersonation.View),
  screen("tenants", ["tenants"], () => import("@/pages/tenants/list").then(m => m.TenantsListPage), MultitenancyPermissions.Tenants.View),
  screen("tenants/new", ["tenants"], () => import("@/pages/tenants/create").then(m => m.CreateTenantPage), MultitenancyPermissions.Tenants.View),
  screen("tenants/:id", ["tenants", "impersonation"], () => import("@/pages/tenants/detail").then(m => m.TenantDetailPage), MultitenancyPermissions.Tenants.View),
  {
    ...screen("billing", ["billing"], () => import("@/pages/billing/layout").then(m => m.BillingLayout), BillingPermissions.View),
    children: [
      { index: true, element: <Navigate to="/billing/invoices" replace /> },
      screen("plans", ["billing"], () => import("@/pages/billing/plans-list").then(m => m.PlansListPage), BillingPermissions.View),
      screen("invoices", ["billing"], () => import("@/pages/billing/invoices-list").then(m => m.InvoicesListPage), BillingPermissions.View),
      screen("invoices/:invoiceId", ["billing"], () => import("@/pages/billing/invoice-detail").then(m => m.InvoiceDetailPage), BillingPermissions.View),
      screen("topups", ["billing"], () => import("@/pages/billing/topups-list").then(m => m.TopupsListPage), BillingPermissions.View),
    ],
  },
  screen("audits", ["audits"], () => import("@/pages/audits/list").then(m => m.AuditsListPage), AuditingPermissions.AuditTrails.View),
  { path: "audits/:id", element: <RouteGuard perms={[AuditingPermissions.AuditTrails.View]}><Navigate replace to="/audits" /></RouteGuard> },
  screen("webhooks", ["webhooks"], () => import("@/pages/webhooks/list").then(m => m.WebhooksListPage), WebhooksPermissions.Subscriptions.View),
  screen("webhooks/:id", ["webhooks"], () => import("@/pages/webhooks/detail").then(m => m.WebhookDetailPage), WebhooksPermissions.Subscriptions.View),
  { path: "*", Component: NotFoundPage },
]

export const router = createBrowserRouter([{
  errorElement: <RouteError />,
  hydrateFallbackElement: <LoadingRow />,
  children: [
    { path: "/login", Component: LoginPage },
    screen("/forgot-password", [], () => import("@/pages/auth/forgot-password").then(m => m.ForgotPasswordPage)),
    screen("/reset-password", [], () => import("@/pages/auth/reset-password").then(m => m.ResetPasswordPage)),
    screen("/confirm-email", [], () => import("@/pages/auth/confirm-email").then(m => m.ConfirmEmailPage)),
    { element: <ProtectedRoute />, children: [{ Component: AppShell, children: privateRoutes }] },
  ],
}])
