import { expect, type Page } from '@playwright/test'
import type { InvoiceDto } from '../../src/api/billing'
import { mockJsonResponse, mockProblemDetails, testWithListChecks as test } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const api = '**/api/v1/billing/invoices'
const description = 'Monthly fee for Orbit Standard'

function subscription(currency: string, amount: number): InvoiceDto {
  return {
    id: '2376371b-8f51-4569-848e-e03b75e6b4e8',
    invoiceNumber: 'INV-2026-0310',
    status: 'Draft',
    purpose: 'Subscription',
    tenantId: 'acme',
    periodYear: 2026,
    periodMonth: 6,
    periodStartUtc: '2026-06-01T00:00:00Z',
    periodEndUtc: '2026-07-01T00:00:00Z',
    createdAtUtc: '2026-07-01T08:00:00Z',
    currency,
    subtotalAmount: amount,
    lineItems: [{
      id: 'afd3bf6a-40e1-4406-828b-e421351aa12b',
      kind: 'BaseFee', description, quantity: 1, unitPrice: amount, amount,
    }],
  }
}

const draft = subscription('USD', 129.5)
const issued = {
  ...draft,
  id: 'ac6977ef-af0a-4790-b853-738befbc6f45',
  invoiceNumber: 'INV-2026-0311',
  lineItems: [{ ...draft.lineItems[0], id: '1a8e7ad2-ca72-47a3-9806-2bc1ee8d64ec' }],
  status: 'Issued',
  issuedAtUtc: '2026-07-02T09:00:00Z',
  dueAtUtc: '2026-07-16T09:00:00Z',
}

async function grantBilling(page: Page, role: 'viewer' | 'manager') {
  const permissions = ['Permissions.Billing.View']
  if (role === 'manager') permissions.push('Permissions.Billing.Manage')
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
}

async function openInvoice(page: Page, record = draft) {
  await mockJsonResponse(page, `${api}/${record.id}`, record, { method: 'GET' })
  await page.goto(`/billing/invoices/${record.id}`)
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: record.invoiceNumber, exact: true })).toBeVisible()
  await expect(main.getByText(description, { exact: true })).toBeVisible()
  return main
}

const actions = {
  issue: { name: 'Confirm · Issue invoice', status: 'Issued', notice: 'Invoice issued' },
  pay: { name: 'Confirm · Mark as paid', status: 'Paid', notice: 'Marked paid' },
  void: { name: 'Confirm · Void invoice', status: 'Void', notice: 'Invoice voided' },
}

async function confirmAction(page: Page, record: typeof draft, command: keyof typeof actions) {
  const { name, status, notice } = actions[command]
  const detail = `${api}/${record.id}`
  const endpoint = `${detail}/${command}`
  await page.route(endpoint, async route => {
    if (route.request().method() !== 'POST') return route.fallback()
    const updated = { ...record, status }
    await mockJsonResponse(page, detail, updated, { method: 'GET' })
    await route.fulfill({ json: updated })
  })

  const button = page.getByRole('button', { name, exact: true })
  await expect(button).toBeEnabled()
  const [request] = await Promise.all([page.waitForRequest(endpoint), button.click()])
  expect(request.method()).toBe('POST')
  await expect(page.getByText(notice, { exact: true })).toBeVisible()
  await expect(page.getByRole('main').getByText(status, { exact: true })).toBeVisible()
  return request
}

test('Omani Arabic shows the rial code as plain text in a left-to-right amount', async ({ page }) => {
  await grantBilling(page, 'viewer')
  await page.addInitScript(() => localStorage.setItem('GhaylStack.admin.lng', 'ar-OM'))
  const main = await openInvoice(page, subscription('OMR', 1250.5))
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')

  const amount = main.locator('[data-currency="OMR"]').first()
  await expect(amount).toBeVisible()
  await expect(amount).toContainText('1,250.500')
  await expect(amount).toHaveAttribute('dir', 'ltr')
  await expect(amount).toHaveCSS('direction', 'ltr')
  await expect(amount.locator('svg, img, [data-omr-symbol]')).toHaveCount(0)
  const code = amount.getByText('OMR', { exact: true })
  await expect(code).toBeVisible()
  await expect(code).toHaveCSS('mask-image', 'none')
})

test('a dollar draft shows its number, status, subtotal and monthly base fee', async ({ page }) => {
  await grantBilling(page, 'manager')
  const main = await openInvoice(page)
  await expect(main.getByText('Draft', { exact: true })).toBeVisible()
  await expect(main.getByRole('definition').getByText('$129.50', { exact: true })).toBeVisible()
  const fee = main.getByRole('row').filter({ hasText: description })
  await expect(fee.getByRole('cell', { name: 'BaseFee', exact: true })).toBeVisible()
  await expect(fee.getByRole('cell', { name: description, exact: true })).toBeVisible()
})

test('issuing a draft keeps each same-description charge attached to its row on reorder', async ({ page }) => {
  await grantBilling(page, 'manager')
  const first = { ...draft.lineItems[0], unitPrice: 40, amount: 40 }
  const second = { ...first, id: '34ba1792-2acd-41f5-80f7-bf126a26dc08', unitPrice: 89.5, amount: 89.5 }
  await mockJsonResponse(page, `${api}/${draft.id}`, {
    ...draft, lineItems: [first, second],
  }, { method: 'GET' })
  await page.goto(`/billing/invoices/${draft.id}`)
  const rows = page.getByRole('row').filter({ hasText: description })
  await expect(rows).toHaveCount(2)
  const amounts = rows.locator('td:last-child')
  await expect(amounts).toHaveText(['$40.00', '$89.50'])
  const original = await rows.elementHandles()

  await confirmAction(page, { ...draft, lineItems: [second, first] }, 'issue')
  await expect(amounts).toHaveText(['$89.50', '$40.00'])
  expect(await rows.evaluateAll((current, before) =>
    current[0] === before[1] && current[1] === before[0], original)).toBe(true)
})

test('a viewer can read both invoice states without management controls', async ({ page }) => {
  await grantBilling(page, 'viewer')
  for (const record of [draft, issued]) {
    const main = await openInvoice(page, record)
    await expect(main.getByText(record.status, { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: /issue invoice/i, includeHidden: true })).toHaveCount(0)
    await expect(page.getByRole('button', { name: /mark as paid/i, includeHidden: true })).toHaveCount(0)
    await expect(page.getByRole('button', { name: /void invoice/i, includeHidden: true })).toHaveCount(0)
    await expect(page.getByRole('button', { name: /download pdf/i, includeHidden: true })).toHaveCount(0)
  }
})

test('a detail failure replaces loading indicators with the server problem', async ({ page }) => {
  await grantBilling(page, 'viewer')
  const detail = 'The invoice register is temporarily unavailable.'
  const endpoint = `${api}/${draft.id}`
  await mockProblemDetails(page, endpoint, 500, { detail })
  const [response] = await Promise.all([
    page.waitForResponse(endpoint),
    page.goto(`/billing/invoices/${draft.id}`),
  ])
  expect(response.request().method()).toBe('GET')
  expect(response.status()).toBe(500)
  await expect(page.getByRole('main').getByRole('alert')).toContainText(detail)
  await expect(page.getByText(/loading/i)).toHaveCount(0)
})

test('issuing a draft posts to that invoice and confirms the issue', async ({ page }) => {
  await grantBilling(page, 'manager')
  await openInvoice(page)
  await confirmAction(page, draft, 'issue')
})

test('marking an issued invoice as paid records payment against its own id', async ({ page }) => {
  await grantBilling(page, 'manager')
  await openInvoice(page, issued)
  await confirmAction(page, issued, 'pay')
})

test('the PDF download uses a root-tenant GET with a bearer header', async ({ page }) => {
  await grantBilling(page, 'manager')
  const endpoint = `${api}/${draft.id}/pdf`
  await page.route(endpoint, route => route.fulfill({
    contentType: 'application/pdf',
    body: '%PDF-1.4\n% Local billing fixture\n%%EOF\n',
  }))
  const main = await openInvoice(page)
  const button = main.getByRole('button', { name: 'Download PDF', exact: true })
  await expect(button).toBeEnabled()
  const [request, download] = await Promise.all([
    page.waitForRequest(endpoint),
    page.waitForEvent('download'),
    button.click(),
  ])
  expect(request.method()).toBe('GET')
  const authorization = await request.headerValue('authorization')
  expect(/^Bearer \S+$/i.test(authorization ?? '')).toBe(true)
  expect(await request.headerValue('tenant')).toBe('root')
  expect(await download.failure()).toBeNull()
})

test('voiding a draft sends the entered reason verbatim', async ({ page }) => {
  await grantBilling(page, 'manager')
  const main = await openInvoice(page)
  const reason = 'Duplicate subscription charge for June 2026'
  await main.getByRole('textbox', { name: 'Reason', exact: true }).fill(reason)
  const request = await confirmAction(page, draft, 'void')
  expect(request.postDataJSON()).toMatchObject({ reason })
})
