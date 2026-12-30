import type { Page } from '@playwright/test'
import { mockJsonResponse } from './api-mocks'
import { TEST_USER } from './auth-seed'

type PageMetadata = {
  pageNumber: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export function paged<T>(items: T[], overrides: Partial<PageMetadata> = {}) {
  const {
    pageNumber = 1,
    pageSize = 20,
    totalCount = items.length,
    totalPages = Math.max(1, Math.ceil(totalCount / pageSize)),
  } = overrides
  return {
    items,
    pageNumber,
    pageSize,
    totalCount,
    totalPages,
    hasPrevious: pageNumber > 1,
    hasNext: pageNumber < totalPages,
  }
}

export const ADMIN_PROFILE = Object.freeze({
  id: TEST_USER.sub,
  userName: 'rootadmin',
  email: TEST_USER.email,
  firstName: TEST_USER.firstName,
  lastName: TEST_USER.lastName,
  phoneNumber: '',
  imageUrl: null,
  isActive: true,
  emailConfirmed: true,
  twoFactorEnabled: false,
})

export const ADMIN_PERMS = Object.freeze([
  'Permissions.AuditTrails.View',
  'Permissions.AuditTrails.ViewCrossTenant',
  'Permissions.Billing.Manage',
  'Permissions.Billing.View',
  'Permissions.Impersonation.Revoke',
  'Permissions.Impersonation.View',
  'Permissions.RoleClaims.Update',
  'Permissions.RoleClaims.View',
  'Permissions.Roles.Create',
  'Permissions.Roles.Delete',
  'Permissions.Roles.Update',
  'Permissions.Roles.View',
  'Permissions.Sessions.Revoke',
  'Permissions.Sessions.RevokeAll',
  'Permissions.Sessions.View',
  'Permissions.Sessions.ViewAll',
  'Permissions.Tenants.Create',
  'Permissions.Tenants.Update',
  'Permissions.Tenants.UpdateTheme',
  'Permissions.Tenants.UpgradeSubscription',
  'Permissions.Tenants.View',
  'Permissions.Tenants.ViewTheme',
  'Permissions.UserRoles.Update',
  'Permissions.UserRoles.View',
  'Permissions.Users.Create',
  'Permissions.Users.Delete',
  'Permissions.Users.Impersonate',
  'Permissions.Users.ManageRoles',
  'Permissions.Users.Search',
  'Permissions.Users.Update',
  'Permissions.Users.View',
  'Permissions.Webhooks.Create',
  'Permissions.Webhooks.Delete',
  'Permissions.Webhooks.Test',
  'Permissions.Webhooks.View',
])

export async function installAdminShellMocks(
  page: Page,
  perms: readonly string[] = ADMIN_PERMS,
): Promise<void> {
  await mockJsonResponse(page, '**/api/v1/identity/profile', ADMIN_PROFILE)
  await mockJsonResponse(page, '**/api/v1/identity/permissions', perms)
  await mockJsonResponse(page, '**/api/v1/notifications**', [])
  await mockJsonResponse(page, '**/api/v1/notifications/unread-count**', 0)

  await page.route('**/api/v1/realtime/**', route => route.abort())
  await page.route('**/negotiate**', route => route.abort())
}
