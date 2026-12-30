import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const selected = {
  id: 'valley-print',
  name: 'Valley Print',
  adminEmail: 'studio@valley.example',
  isActive: true,
  issuer: null,
  hasConnectionString: false,
  expiryState: 'Active',
  validUpto: '2030-08-04T00:00:00Z',
  graceEndsUtc: '2030-08-11T00:00:00Z',
  plan: 'free',
}

const defaults = {
  isDefault: true,
  lightPalette: {
    primary: '#2563EB', secondary: '#0F172A', tertiary: '#6366F1',
    background: '#F8FAFC', surface: '#FFFFFF', error: '#DC2626',
    warning: '#F59E0B', success: '#16A34A', info: '#0284C7',
  },
  darkPalette: {
    primary: '#38BDF8', secondary: '#94A3B8', tertiary: '#818CF8',
    background: '#0B1220', surface: '#111827', error: '#F87171',
    warning: '#FBBF24', success: '#22C55E', info: '#38BDF8',
  },
  brandAssets: { logoUrl: null, logoDarkUrl: null, faviconUrl: null },
  typography: { fontFamily: 'Inter', headingFontFamily: 'Inter', fontSizeBase: 16, lineHeightBase: 1.5 },
  layout: { borderRadius: '0.5rem', defaultElevation: 1 },
}

const view = 'Permissions.Tenants.View'
const inspect = 'Permissions.Tenants.ViewTheme'
const update = 'Permissions.Tenants.UpdateTheme'
const api = '/api/v1/tenants/theme'
const readError = 'Branding is read-only for this tenant.'

async function openBranding(page: Page, permissions = [view, inspect, update], denied = false) {
  const themeCalls: string[] = []
  page.on('request', request => {
    if (new URL(request.url()).pathname.startsWith(api)) themeCalls.push(request.method())
  })
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, `**/api/v1/tenants/${selected.id}/status`, selected)
  await mockJsonResponse(page, `**/api/v1/tenants/${selected.id}/provisioning`, {
    tenantId: selected.id, status: 'Completed', currentStep: 'CacheWarm', steps: [],
  })
  if (denied) {
    await mockProblemDetails(page, `**${api}`, 403, { title: 'Forbidden', detail: readError })
  } else {
    await mockJsonResponse(page, `**${api}`, defaults, { method: 'GET' })
  }
  await mockJsonResponse(page, `**${api}`, { ...defaults, isDefault: false }, { method: 'PUT' })
  await mockJsonResponse(page, `**${api}/reset`, defaults, { method: 'POST' })
  await page.route('**/valley-logo.svg', route => route.fulfill({
    contentType: 'image/svg+xml',
    body: '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><circle cx="8" cy="8" r="7"/></svg>',
  }))

  await page.goto('/tenants/' + selected.id)
  await expect(page.getByRole('heading', { level: 1, name: selected.name, exact: true })).toBeVisible()
  return {
    logo: page.getByLabel('Logo URL', { exact: true }),
    logoUrl: new URL('/valley-logo.svg', page.url()).href,
    save: page.getByRole('button', { name: 'Save branding', exact: true }),
    themeCalls,
  }
}

test('the default editor exposes both palettes and each separate brand asset', async ({ page }) => {
  const { logo } = await openBranding(page)
  await expect(page.getByRole('heading', { name: 'Branding', exact: true })).toBeVisible()
  await expect(page.getByText('default', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Light palette' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Dark palette' })).toBeVisible()
  await expect(logo).toBeVisible()
  await expect(page.getByLabel('Logo URL (dark mode)', { exact: true })).toBeVisible()
  await expect(page.getByLabel('Favicon URL', { exact: true })).toBeVisible()
})

test('changing the light logo marks the form dirty and enables save', async ({ page }) => {
  const { logo, logoUrl, save } = await openBranding(page)
  await expect(save).toBeVisible()
  await expect(save).toBeDisabled()
  await logo.fill(logoUrl)
  await expect(save).toBeEnabled()
  await expect(page.getByText('unsaved', { exact: true })).toBeVisible()
})

test('saving updates the selected tenant logo and retains the light primary', async ({ page }) => {
  const { logo, logoUrl, save } = await openBranding(page)
  await expect(logo).toBeVisible()
  await logo.fill(logoUrl)
  const [request] = await Promise.all([
    page.waitForRequest(req => req.method() === 'PUT' && new URL(req.url()).pathname === api),
    save.click(),
  ])
  expect(await request.headerValue('tenant')).toBe(selected.id)
  expect(request.postDataJSON()).toMatchObject({
    brandAssets: { logoUrl },
    lightPalette: { primary: '#2563EB' },
  })
})

test('reset targets the selected tenant and announces the restored defaults', async ({ page }) => {
  await openBranding(page)
  const reset = page.getByRole('button', { name: 'Reset branding to defaults' })
  await expect(reset).toBeVisible()
  const [request] = await Promise.all([
    page.waitForRequest(req => req.method() === 'POST' && new URL(req.url()).pathname === api + '/reset'),
    reset.click(),
  ])
  expect(await request.headerValue('tenant')).toBe(selected.id)
  await expect(page.getByText('Branding reset to defaults', { exact: true })).toBeVisible()
})

test('a forbidden theme response explains the restriction and removes save', async ({ page }) => {
  const { save } = await openBranding(page, [view, inspect, update], true)
  await expect(page.getByRole('alert').filter({ hasText: readError })).toBeVisible()
  await expect(save).toHaveCount(0)
})

test('tenant visibility alone does not cause a theme request', async ({ page }) => {
  const { save, themeCalls } = await openBranding(page, [view])
  await expect(page.getByText(selected.adminEmail, { exact: true })).toBeVisible()
  await expect(save).toHaveCount(0)
  expect(themeCalls).toHaveLength(0)
})

test('a branding reader cannot edit or inject the tenant palette into the console', async ({ page }) => {
  const { logo, save } = await openBranding(page, [view, inspect])
  await expect(logo).toBeVisible()
  await expect(logo).toBeDisabled()
  await expect(save).toHaveCount(0)
  await expect(page.locator('style[data-tenant-palette]')).toHaveCount(0)
})
