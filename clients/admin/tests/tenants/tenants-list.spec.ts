import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks, paged } from '../helpers/shell-mocks'

const tenant = {
  id: 'cedar-mill',
  name: 'Cedar Mill',
  adminEmail: 'director@cedar.example',
  isActive: true,
  hasConnectionString: false,
  issuer: null,
  plan: 'free',
  expiryState: 'Active',
  validUpto: '2030-06-01T00:00:00Z',
  graceEndsUtc: '2030-06-08T00:00:00Z',
}

async function registry(page: Page, items: typeof tenant[], permissions = [...ADMIN_PERMS]) {
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await page.route(url => url.pathname === '/api/v1/tenants/', route => {
    if (route.request().method() !== 'GET') return route.fallback()
    return route.fulfill({ json: paged(items) })
  })
  await page.goto('/tenants')
  await expect(page.getByRole('heading', { name: 'Registry', exact: true })).toBeVisible()
  return page.getByRole('button', { name: 'New tenant', exact: true })
}

test('the registry table associates the contact address with its tenant', async ({ page }) => {
  await registry(page, [tenant])
  const table = page.getByRole('table', { name: 'Registry' })
  const entry = table.getByRole('button', { name: tenant.name })
  await expect(entry).toBeVisible()
  await expect(entry.getByText(tenant.adminEmail, { exact: true })).toBeVisible()
})

test('an empty registry invites the operator to provision the first tenant', async ({ page }) => {
  await registry(page, [])
  await expect(page.getByRole('heading', { name: 'No tenants yet.', exact: true })).toBeVisible()
  await expect(page.getByText('Provision the first tenant to get started.', { exact: true })).toBeVisible()
})

test('new tenant opens a dialog over the registry without changing the URL', async ({ page }) => {
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [], { method: 'GET' })
  const create = await registry(page, [tenant])
  await create.click()
  const dialog = page.getByRole('dialog', { name: 'New tenant' })
  await expect(dialog.getByRole('heading', { name: 'New tenant', exact: true })).toBeVisible()
  await expect(page).toHaveURL('/tenants')
})

test('an operator without create permission can still browse the registry', async ({ page }) => {
  const permissions = ADMIN_PERMS.filter(grant => grant !== 'Permissions.Tenants.Create')
  const create = await registry(page, [tenant], permissions)
  await expect(page.getByRole('button', { name: tenant.name })).toBeVisible()
  await expect(create).toHaveCount(0)
})
