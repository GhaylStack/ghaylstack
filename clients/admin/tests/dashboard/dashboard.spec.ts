import { expect, test } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks, paged } from '../helpers/shell-mocks'

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)

  const tenants = Array.from({ length: 12 }, (_, index) => ({
    id: 'island-' + index,
    name: 'Island ' + index,
    isActive: true,
  }))
  const plans = [
    { id: 'shore', name: 'Shore', isActive: true },
    { id: 'ocean', name: 'Ocean', isActive: true },
  ]
  const ledger = Array.from({ length: 134 }, (_, index) => ({
    id: 'invoice-' + index,
    tenantId: 'island-' + (index % tenants.length),
    status: 'Paid',
  }))
  const firstPage = paged(ledger.slice(0, 50), { pageSize: 50, totalCount: ledger.length })
  const tenantSummary = paged(tenants.slice(0, 1), { pageSize: 1, totalCount: tenants.length })

  await mockJsonResponse(page, '**/api/v1/tenants/?*', tenantSummary, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/billing/plans?*', plans, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/billing/invoices?*', firstPage, { method: 'GET' })
  await page.goto('/')
})

test('Overview greets the signed-in operator by first name', async ({ page }) => {
  const main = page.getByRole('main')
  const name = 'Overview, ' + ADMIN_PROFILE.firstName
  await expect(main.getByRole('heading', { name, exact: true })).toBeVisible()
})

test('Overview summarizes tenants, plan availability and the entire invoice ledger', async ({ page }) => {
  const cards = page.getByRole('main').locator('.stat')
  const metric = (name: string) => cards.filter({ has: page.getByText(name, { exact: true }) })
  for (const label of ['Tenants', 'Plans', 'Invoices', 'Outstanding']) {
    await expect(cards.getByText(label, { exact: true })).toBeVisible()
  }
  await expect(metric('Tenants').getByText('12', { exact: true })).toBeVisible()
  await expect(metric('Plans').getByText('2 active', { exact: true })).toBeVisible()
  await expect(metric('Invoices').getByText('134 total ledger', { exact: true })).toBeVisible()
})

test('Entry points link to each operator workspace', async ({ page }) => {
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Entry points', exact: true })).toBeVisible()
  const destinations = {
    Tenants: '/tenants',
    Users: '/users',
    Billing: '/billing/plans',
    Invoices: '/billing/invoices',
  }
  for (const [name, path] of Object.entries(destinations)) {
    const title = page.getByRole('heading', { name, exact: true })
    const link = main.getByRole('link').filter({ has: title })
    await expect(link).toBeVisible()
    await expect(link).toHaveAttribute('href', path)
  }
})
