import { expect, type Page } from '@playwright/test'
import type { InvoiceDto } from '../../src/api/billing'
import { mockJsonResponse, testWithListChecks as test } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks, paged } from '../helpers/shell-mocks'

const draft = {
  id: 'ed63fbc1-667e-4c21-bbd1-f87f6145255e',
  invoiceNumber: 'INV-2026-0472',
  status: 'Draft',
  purpose: 'Subscription',
  tenantId: 'acme',
  periodYear: 2026,
  periodMonth: 7,
  periodStartUtc: '2026-07-01T00:00:00Z',
  periodEndUtc: '2026-08-01T00:00:00Z',
  createdAtUtc: '2026-08-01T09:00:00Z',
  currency: 'USD',
  subtotalAmount: 78,
}

async function openInvoices(page: Page, items = [draft]) {
  const permissions = ['Permissions.Billing.View']
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, '**/api/v1/billing/invoices?**', paged(items), { method: 'GET' })
  await mockJsonResponse(page, `**/api/v1/billing/invoices/${draft.id}`, {
    ...draft,
    lineItems: [{
      id: '128bba13-8bf9-4aeb-9de3-60259b6bd105',
      kind: 'BaseFee',
      description: 'July subscription',
      quantity: 1,
      unitPrice: draft.subtotalAmount,
      amount: draft.subtotalAmount,
    }],
  } satisfies InvoiceDto, { method: 'GET' })
  await page.goto('/billing/invoices')
  return page.getByRole('main')
}

test('the invoice table identifies a draft by its displayed number', async ({ page }) => {
  const main = await openInvoices(page)
  await expect(main.getByRole('heading', { name: 'Invoices', exact: true })).toBeVisible()
  const row = main.getByRole('row').filter({
    has: page.getByRole('button', { name: draft.invoiceNumber, exact: true }),
  })
  await expect(row.getByText(draft.invoiceNumber, { exact: true })).toBeVisible()
  await expect(row.getByText('Draft', { exact: true })).toBeVisible()
})

test('empty results explain that the current filters matched no invoices', async ({ page }) => {
  const main = await openInvoices(page, [])
  await expect(main.getByText('No invoices match the current filters.', { exact: true })).toBeVisible()
})

test('selecting the invoice number opens the matching record by id', async ({ page }) => {
  const main = await openInvoices(page)
  await main.getByRole('button', { name: draft.invoiceNumber, exact: true }).click()
  await expect(page).toHaveURL(`/billing/invoices/${draft.id}`)
  await expect(main.getByRole('heading', { name: draft.invoiceNumber, exact: true })).toBeVisible()
})
