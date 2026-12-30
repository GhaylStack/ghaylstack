import { expect, test, type Locator, type Page, type Request } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks, paged } from '../helpers/shell-mocks'

const registry = '/api/v1/tenants/'
const catalog = '/api/v1/billing/plans'
const id = 'acme-corp'
const detail = registry + id
const plans = [
  { key: 'free', name: 'Free', isTrial: true, monthlyBasePrice: 0 },
  { key: 'pro', name: 'Pro', isTrial: false, monthlyBasePrice: 50 },
].map(plan => ({ ...plan, currency: 'OMR', interval: 'Monthly', isActive: true }))

function postedTo(request: Request, path: string) {
  return request.method() === 'POST' && new URL(request.url()).pathname === path
}

async function submit(page: Page, button: Locator, path: string) {
  const [request] = await Promise.all([
    page.waitForRequest(request => postedTo(request, path)),
    button.click(),
  ])
  return request.postDataJSON()
}

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  const day = 86_400_000
  const now = Date.now()
  const status = {
    id, name: 'Acme Corp', adminEmail: 'billing@acme.example',
    plan: 'pro', isActive: true, expiryState: 'InGrace',
    validUpto: new Date(now - day).toISOString(),
    graceEndsUtc: new Date(now + 6 * day).toISOString(),
    hasConnectionString: false, issuer: id,
  }
  await page.route(url => url.pathname === registry, route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: paged([]) })
    if (postedTo(route.request(), registry)) return route.fulfill({ status: 201, json: { id } })
    return route.fallback()
  })
  await mockJsonResponse(page, `**${catalog}**`, plans, { method: 'GET' })
  await mockJsonResponse(page, `**${catalog}`, { key: 'team-annual' }, { method: 'POST', status: 201 })
  await mockJsonResponse(page, `**${detail}/status`, status, { method: 'GET' })
  await mockJsonResponse(page, `**${detail}/provisioning`, {
    tenantId: id, status: 'Completed', currentStep: 'CacheWarm', steps: [],
  }, { method: 'GET' })
  await mockJsonResponse(page, `**${detail}/renew`, { tenantId: id }, { method: 'POST' })
  await mockJsonResponse(page, `**${detail}/adjust-validity`, { tenantId: id }, { method: 'POST' })
  await mockJsonResponse(page, '**/api/v1/identity/impersonation/grants**', [])
  await mockJsonResponse(page, '**/api/v1/tenants/theme', { isDefault: true })
})

test('the operator can replace the free trial with Pro at creation', async ({ page }) => {
  await page.goto('/tenants')
  await page.getByRole('button', { name: 'New tenant' }).click()
  const dialog = page.getByRole('dialog', { name: 'New tenant' })
  const selector = dialog.getByRole('button', { name: 'Billing plan' })
  await expect(selector).toBeVisible()
  await expect(selector).toHaveText('Free')
  await selector.click()
  await page.getByRole('menuitem', { name: 'Pro', exact: true }).click()
  await expect(selector).toHaveText('Pro')
  await dialog.getByLabel('Display name').fill('Acme Corp')
  await expect(dialog.getByLabel('Identifier', { exact: true })).toHaveValue(id)
  await dialog.getByLabel('Admin email').fill('billing@acme.example')
  await dialog.getByRole('button', { name: 'Generate strong password' }).click()
  const request = await submit(page, dialog.getByRole('button', { name: 'Create tenant' }), registry)
  expect(request.id).toBe(id)
  expect(request.planKey).toBe('pro')
})

test('renew the current Pro subscription during its grace period', async ({ page }) => {
  await page.goto('/tenants/' + id)
  const renew = page.getByRole('button', { name: 'Renew / change plan' })
  await expect(renew).toBeVisible()
  await expect(page.getByText('In grace', { exact: true })).toBeVisible()
  await expect(page.getByRole('definition').filter({ hasText: /^pro$/ })).toBeVisible()
  await renew.click()
  const dialog = page.getByRole('dialog', { name: 'Renew subscription' })
  await expect(dialog.getByRole('heading', { name: 'Renew subscription' })).toBeVisible()
  const request = await submit(page, dialog.getByRole('button', { name: 'Renew' }), detail + '/renew')
  expect(request).toMatchObject({ tenantId: id, planKey: 'pro' })
})

test('an explicit expiry date is sent as a timestamp for this tenant', async ({ page }) => {
  await page.goto('/tenants/' + id)
  const adjust = page.getByRole('button', { name: 'Adjust validity' })
  await expect(adjust).toBeVisible()
  await adjust.click()
  const dialog = page.getByRole('dialog', { name: 'Adjust validity' })
  await expect(dialog.getByRole('heading', { name: 'Adjust validity' })).toBeVisible()
  await dialog.getByLabel('Valid until').fill('2026-09-15')
  const confirm = dialog.getByRole('button', { name: 'Adjust validity' })
  const request = await submit(page, confirm, detail + '/adjust-validity')
  expect(request.tenantId).toBe(id)
  expect(request.validUpto).toMatch(/^2026-09-15T/)
  expect(Number.isFinite(Date.parse(request.validUpto))).toBe(true)
})

async function newPlan(page: Page) {
  await page.goto('/billing/plans')
  await page.getByRole('button', { name: 'New plan' }).click()
  const dialog = page.getByRole('dialog', { name: 'New plan' })
  await expect(dialog.getByRole('heading', { name: 'New plan' })).toBeVisible()
  await expect(dialog.getByLabel('Annual price')).toBeHidden()
  await dialog.getByLabel('Key', { exact: true }).fill('team-annual')
  await dialog.getByLabel('Display name').fill('Team Annual')
  return {
    dialog,
    monthly: dialog.getByLabel('Monthly base price'),
    create: dialog.getByRole('button', { name: 'Create plan' }),
  }
}

test('a yearly plan sends both the annual and monthly prices as numbers', async ({ page }) => {
  const { dialog, monthly, create } = await newPlan(page)
  const annual = dialog.getByLabel('Annual price')
  await dialog.getByRole('button', { name: 'Billing interval' }).click()
  await page.getByRole('menuitem', { name: 'Yearly' }).click()
  await expect(annual).toBeVisible()
  await monthly.fill('50')
  await annual.fill('500')
  const request = await submit(page, create, catalog)
  expect(request).toMatchObject({
    key: 'team-annual', interval: 'Yearly', annualPrice: 500, monthlyBasePrice: 50,
  })
})

test('a negative monthly price blocks even a forced attempt to create a plan', async ({ page }) => {
  let posts = 0
  page.on('request', request => {
    if (postedTo(request, catalog)) posts++
  })
  const { dialog, monthly, create } = await newPlan(page)
  await monthly.fill('-1')
  await monthly.blur()
  const error = dialog.getByRole('alert')
  await expect(error).toBeVisible()
  await expect(error).toHaveText('Must be a non-negative number.')
  await expect(create).toBeDisabled()
  await create.click({ force: true })
  await expect(create).toBeDisabled()
  expect(posts).toBe(0)
})

test('editing Pro loads its display name and locks the existing key', async ({ page }) => {
  await page.goto('/billing/plans')
  await page.getByRole('button', { name: 'Edit Pro', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Edit plan' })
  await expect(dialog.getByRole('heading', { name: 'Edit plan' })).toBeVisible()
  await expect(dialog.getByLabel('Display name')).toHaveValue('Pro')
  await expect(dialog.getByLabel('Key', { exact: true })).toBeDisabled()
})
