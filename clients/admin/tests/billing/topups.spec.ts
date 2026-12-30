import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks, paged } from '../helpers/shell-mocks'

const requests = '**/api/v1/billing/wallet/topup-requests'
const pending = {
  id: 'da2f3bad-ddba-4917-81f0-94364fcee31f',
  tenantId: 'acme',
  currency: 'USD',
  amount: 500,
  status: 'Pending',
  createdAtUtc: '2026-09-11T11:03:00Z',
}

async function openRequests(page: Page, items = [pending]) {
  const permissions = ['Permissions.Billing.View', 'Permissions.Billing.Manage']
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, `${requests}?**`, paged(items), { method: 'GET' })
  await page.goto('/billing/topups')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Top-up requests', exact: true })).toBeVisible()
  const row = main.getByRole('row').filter({
    has: page.getByRole('cell', { name: '$500.00', exact: true }),
  })
  await expect(row.getByText('$500.00', { exact: true })).toBeVisible()
  return row
}

test('the pending USD request shows the tenant and an approval action', async ({ page }) => {
  const row = await openRequests(page)
  await expect(row.getByRole('cell', { name: 'tenant acme', exact: true })).toBeVisible()
  await expect(row.getByRole('cell', { name: 'Pending', exact: true })).toBeVisible()
  await expect(row.getByRole('button', { name: 'Approve', exact: true })).toBeVisible()
})

test('approval generates an invoice for the selected request', async ({ page }) => {
  const other = { ...pending, id: 'e2037bbb-0160-4356-8b48-5786ef9d71d0', amount: 60 }
  const row = await openRequests(page, [other, pending])
  const approval = `${requests}/${pending.id}/approve`
  const invoiceId = '4bf25208-4ab5-4276-bba9-b1a35e1f91ec'
  await page.route(approval, async route => {
    if (route.request().method() !== 'POST') return route.fallback()
    const invoiced = { ...pending, status: 'Invoiced', invoiceId }
    await mockJsonResponse(page, `${requests}?**`, paged([other, invoiced]), { method: 'GET' })
    await route.fulfill({ json: { invoiceId } })
  })

  await row.getByRole('button', { name: 'Approve', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Approve top-up request' })
  await expect(dialog).toContainText('Approve the $500.00 top-up for tenant acme?')
  const [request] = await Promise.all([
    page.waitForRequest(approval),
    dialog.getByRole('button', { name: 'Approve & generate invoice', exact: true }).click(),
  ])

  expect(request.method()).toBe('POST')
  const notice = page.getByRole('listitem').filter({ hasText: 'Invoice generated' })
  await expect(notice.getByText('Invoice generated', { exact: true })).toBeVisible()
  await expect(notice.getByRole('button', { name: 'View invoice', exact: true })).toBeVisible()
  await expect(row.getByRole('cell', { name: 'Invoiced', exact: true })).toBeVisible()
})
