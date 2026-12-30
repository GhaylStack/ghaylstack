import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks } from '../helpers/shell-mocks'

const tenant = {
  id: 'river-post',
  name: 'River Post',
  adminEmail: 'admin@river-post.example',
  isActive: true,
  plan: 'free',
  expiryState: 'Active',
  validUpto: '2030-03-10T00:00:00Z',
  graceEndsUtc: '2030-03-17T00:00:00Z',
  issuer: null,
  hasConnectionString: false,
}
const provisioning = {
  tenantId: tenant.id,
  status: 'Completed',
  currentStep: 'CacheWarm',
  steps: ['SeedDatabase', 'SeedRoles', 'CacheWarm'].map(step => ({ step, status: 'Completed' })),
}
const endpoint = `**/api/v1/tenants/${tenant.id}`

async function openDetail(page: Page, permissions = [...ADMIN_PERMS]) {
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, endpoint + '/status', tenant, { method: 'GET' })
  await mockJsonResponse(page, endpoint + '/provisioning', provisioning, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/identity/impersonation/grants**', [], { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/tenants/theme', {
    isDefault: true,
    lightPalette: { primary: '#2563EB' },
    darkPalette: { primary: '#38BDF8' },
    brandAssets: { logoUrl: null, logoDarkUrl: null, faviconUrl: null },
  }, { method: 'GET' })
  await page.goto('/tenants/' + tenant.id)
  return page.getByRole('heading', { level: 2, name: tenant.name, exact: true })
}

test('the identity panel shows the active tenant and administrator', async ({ page }) => {
  const heading = await openDetail(page)
  await expect(heading).toBeVisible()
  await expect(page.getByText(tenant.id, { exact: true })).toBeVisible()
  await expect(page.getByText(tenant.adminEmail, { exact: true })).toBeVisible()
  const active = page.getByText('Active', { exact: true })
  await expect(active.and(page.locator('span'))).toBeVisible()
  await expect(active.and(page.getByRole('definition'))).toBeVisible()
})

test('the completed pipeline includes database and role seeding', async ({ page }) => {
  await openDetail(page)
  await expect(page.getByRole('heading', { level: 2, name: 'Provisioning', exact: true })).toBeVisible()
  await expect(page.getByText('Completed · CacheWarm', { exact: true })).toBeVisible()
  await expect(page.getByText('SeedDatabase', { exact: true })).toBeVisible()
  await expect(page.getByText('SeedRoles', { exact: true })).toBeVisible()
})

test('tenant and subscription controls disappear when both write grants are absent', async ({ page }) => {
  const permissions = ADMIN_PERMS.filter(grant =>
    grant !== 'Permissions.Tenants.Update' && grant !== 'Permissions.Tenants.UpgradeSubscription',
  )
  const heading = await openDetail(page, permissions)
  await expect(heading).toBeVisible()
  await expect(page.getByRole('button', { name: /activate|deactivate/i })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /renew|change plan/i })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /adjust validity/i })).toHaveCount(0)
})

test('a successful provisioning lookup does not mask a status error', async ({ page }) => {
  // Provisioning starts only after status succeeds. Confirm the healthy pipeline first.
  const [pipeline] = await Promise.all([
    page.waitForResponse(endpoint + '/provisioning'),
    openDetail(page),
  ])
  expect(pipeline.status()).toBe(200)
  await expect(page.getByText('Completed · CacheWarm', { exact: true })).toBeVisible()

  const statusFailure = 'Tenant status unavailable for River Post.'
  await mockProblemDetails(page, endpoint + '/status', 500, {
    title: 'Status lookup failed',
    detail: statusFailure,
  })
  const [failure] = await Promise.all([page.waitForResponse(endpoint + '/status'), page.reload()])
  expect(failure.status()).toBe(500)
  await expect(page.getByText(statusFailure, { exact: true })).toBeVisible()
})
