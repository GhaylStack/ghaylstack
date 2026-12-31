import { expect, type Page } from '@playwright/test'
import type { InvoiceDto } from '../../src/api/billing'
import { mockJsonResponse, mockProblemDetails, testWithListChecks as test } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const invoice = {
  id: '0d282128-d344-45d0-b18a-e708d643ec4a',
  invoiceNumber: 'INV-26-0187',
  tenantId: TEST_USER.tenant,
  createdAtUtc: '2026-04-01T00:00:00Z',
  periodYear: 2026,
  periodMonth: 3,
  dueAtUtc: '2026-04-10T12:00:00Z',
  status: 'Paid',
  currency: 'USD',
  subtotalAmount: 415,
}
const invoiceUrl = `/invoices/${invoice.id}`
const invoiceApi = `**/api/v1/billing${invoiceUrl}`
const invoiceDetail = {
  ...invoice,
  notes: 'Thank you for renewing the Scale plan.',
  lineItems: [
    {
      id: '4e8ced95-ce97-48e8-83fc-c2196ada52bc', kind: 'BaseFee',
      description: 'Scale monthly base charge', quantity: 1, unitPrice: 400, amount: 400,
    },
    {
      id: 'b8c8cebe-4244-4a94-bd9e-411f80a0821d', kind: 'Overage',
      description: 'Storage overage', quantity: 15, unitPrice: 1, amount: 15,
    },
  ],
} satisfies InvoiceDto

test.use({ locale: 'en-US', timezoneId: 'Asia/Muscat' })
test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
})

type Term = {
  state: 'Active' | 'InGrace' | 'Expired'
  daysLeft: number
}

const healthy: Term = { state: 'Active', daysLeft: 30 }
const grace: Term = { state: 'InGrace', daysLeft: -2 }

async function setTerm(page: Page, { state, daysLeft }: Term, plan: string | null = 'Scale') {
  // Anchor the browser and the tenant dates to one instant, including at day boundaries.
  const now = new Date()
  await page.clock.setFixedTime(now)
  const date = (days: number) => new Date(now.getTime() + days * 86_400_000).toISOString()
  const validUpto = date(daysLeft)
  await mockJsonResponse(page, '**/api/v1/tenants/me/status', {
    id: TEST_USER.tenant,
    name: 'Acme Corp',
    adminEmail: 'admin@acme.com',
    hasConnectionString: false,
    issuer: null,
    isActive: true,
    plan,
    validUpto,
    graceEndsUtc: date(daysLeft + 7),
    expiryState: state,
  }, { method: 'GET' })
  const subscription = plan === null ? null : {
    planKey: plan,
    startUtc: date(-45),
    endUtc: validUpto,
    status: state,
  }
  await mockJsonResponse(page, '**/api/v1/billing/subscriptions/me', subscription, { method: 'GET' })
}

async function openOverview(page: Page, term: Term) {
  await setTerm(page, term)
  await mockJsonResponse(page, '**/health/ready', { status: 'Healthy', checks: [] }, { method: 'GET' })
  await page.goto('/')
}

async function openSubscription(page: Page, plan: string | null) {
  await setTerm(page, healthy, plan)
  const usage = [
    { resource: 'ApiCalls', usedUnits: 1800, limitUnits: 3000 },
    { resource: 'StorageBytes', usedUnits: 1048576, limitUnits: 4194304 },
  ]
  await mockJsonResponse(page, '**/api/v1/billing/usage**', plan ? usage : [], { method: 'GET' })
  const recent = paged(plan ? [invoice] : [], { pageSize: 5 })
  await mockJsonResponse(page, '**/api/v1/billing/invoices/me**', recent, { method: 'GET' })
  await page.goto('/subscription')
}

test('a Scale subscriber can inspect usage and follow the invoice number', async ({ page }) => {
  await openSubscription(page, 'Scale')
  await expect(page.getByRole('heading', { name: 'Subscription', exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Scale', exact: true })).toBeVisible()
  const usage = page.getByRole('region', { name: 'Usage by resource' })
  await expect(usage.getByRole('heading', { name: 'Usage by resource' })).toBeVisible()
  await expect(usage.getByText('ApiCalls', { exact: true })).toBeVisible()
  await expect(usage.getByText('StorageBytes', { exact: true })).toBeVisible()
  const recent = page.getByRole('region', { name: 'Recent invoices' })
  await expect(recent.getByRole('heading', { name: 'Recent invoices' })).toBeVisible()
  const link = recent.getByRole('link', { name: invoice.invoiceNumber, exact: true })
  await expect(link).toBeVisible()
  await expect(link).toHaveAttribute('href', invoiceUrl)
  await mockJsonResponse(page, invoiceApi, invoiceDetail, { method: 'GET' })
  await link.click()
  await expect(page).toHaveURL(invoiceUrl)
  await expect(page.getByRole('heading', { name: invoice.invoiceNumber, exact: true })).toBeVisible()
})

test('a tenant with no plan sees the empty subscription message', async ({ page }) => {
  await openSubscription(page, null)
  const plan = page.getByRole('region', { name: 'Plan', exact: true })
  await expect(plan.getByRole('heading', { name: 'No active subscription' })).toBeVisible()
  await expect(plan.getByText(/Your tenant has no plan assigned/)).toBeVisible()
})

const graceWarning = /Your subscription expired\s+—\s+5 days of grace left/
const dismissName = 'Dismiss subscription notice'

test('two days after expiry the warning counts five days left in grace', async ({ page }) => {
  await openOverview(page, grace)
  await expect(page.getByRole('alert').filter({ hasText: graceWarning })).toBeVisible()
})

test('an active term approaching its end warns within the final week', async ({ page }) => {
  await openOverview(page, { state: 'Active', daysLeft: 3 })
  const warning = page.getByRole('alert').filter({ hasText: 'Your subscription expires in 3 days.' })
  await expect(warning).toBeVisible()
})

test('expiry after the grace period cannot be dismissed', async ({ page }) => {
  await openOverview(page, { state: 'Expired', daysLeft: -12 })
  await expect(page.getByText(/Your subscription has expired\./)).toBeVisible()
  await expect(page.getByRole('button', { name: dismissName, includeHidden: true })).toHaveCount(0)
})

test('an ordinary active term has no expiry notice on the loaded overview', async ({ page }) => {
  await openOverview(page, healthy)
  const hour = await page.evaluate(() => new Date().getHours())
  const greeting = hour < 12 ? 'Good morning' : hour < 18 ? 'Good afternoon' : 'Good evening'
  const name = `${greeting}, ${TEST_USER.firstName} ${TEST_USER.lastName}`
  await expect(page.getByRole('heading', { name, exact: true })).toBeVisible()
  await expect(page.getByText('30 days', { exact: true })).toBeVisible()
  await expect(page.getByText(/Your subscription (?:has )?expire/i)).toHaveCount(0)
  await expect(page.getByRole('button', { name: dismissName })).toHaveCount(0)
})

test('dismissing a grace notice removes the entire warning', async ({ page }) => {
  await openOverview(page, grace)
  const warning = page.getByText(graceWarning)
  await expect(warning).toBeVisible()
  await page.getByRole('button', { name: dismissName }).click()
  await expect(page.getByText(/Your subscription expired/i)).toHaveCount(0)
  await expect(page.getByRole('button', { name: dismissName })).toHaveCount(0)
})

async function openInvoice(page: Page) {
  await mockJsonResponse(page, invoiceApi, invoiceDetail, { method: 'GET' })
  await page.goto(invoiceUrl)
  await expect(page.getByRole('heading', { name: invoice.invoiceNumber, exact: true })).toBeVisible()
}

test('the invoice lists both charges, total and billing note', async ({ page }) => {
  await openInvoice(page)
  const items = page.getByRole('region', { name: 'Line items' })
  for (const line of invoiceDetail.lineItems) {
    await expect(items.getByRole('cell', { name: line.description, exact: true })).toBeVisible()
  }
  await expect(items.getByText('Total', { exact: true })).toBeVisible()
  await expect(items.getByText('$415.00', { exact: true })).toBeVisible()
  await expect(items.getByText(invoiceDetail.notes, { exact: true })).toBeVisible()
})

test('reconnecting preserves the row for each reordered charge with a shared label', async ({ page }) => {
  const now = Date.now()
  await page.clock.setFixedTime(now)
  const lines = invoiceDetail.lineItems.map(line => ({ ...line, description: 'Service charge' }))
  await mockJsonResponse(page, invoiceApi, { ...invoiceDetail, lineItems: lines }, { method: 'GET' })
  await page.goto(invoiceUrl)
  const rows = page.getByRole('row').filter({ hasText: 'Service charge' })
  await expect(rows).toHaveCount(2)
  const amounts = rows.locator('td:last-child')
  await expect(amounts).toHaveText(['$400.00', '$15.00'])
  const original = await rows.elementHandles()

  await mockJsonResponse(page, invoiceApi, { ...invoiceDetail, lineItems: [...lines].reverse() }, { method: 'GET' })
  // A reconnect after the cache expires refreshes the mounted invoice in place.
  await page.clock.setFixedTime(now + 60_000)
  await page.evaluate(() => {
    window.dispatchEvent(new Event('offline'))
    window.dispatchEvent(new Event('online'))
  })
  await expect(amounts).toHaveText(['$15.00', '$400.00'])
  expect(await rows.evaluateAll((current, before) =>
    current[0] === before[1] && current[1] === before[0], original)).toBe(true)
})

test('Download PDF retrieves the displayed invoice and completes the download', async ({ page }) => {
  // A blank single-page PDF. All offsets refer to the ASCII data below.
  const pdf = `%PDF-1.4
1 0 obj
<< /Type /Catalog /Pages 2 0 R >>
endobj
2 0 obj
<< /Type /Pages /Kids [3 0 R] /Count 1 >>
endobj
3 0 obj
<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << >> >>
endobj
xref
0 4
0000000000 65535 f\r
0000000009 00000 n\r
0000000058 00000 n\r
0000000115 00000 n\r
trailer
<< /Root 1 0 R /Size 4 >>
startxref
203
%%EOF
`
  const url = `${invoiceApi}/pdf`
  await page.route(url, route => route.fulfill({ contentType: 'application/pdf', body: pdf }))
  await openInvoice(page)
  const [response, download] = await Promise.all([
    page.waitForResponse(url),
    page.waitForEvent('download'),
    page.getByRole('button', { name: 'Download PDF', exact: true }).click(),
  ])
  expect(response.request().method()).toBe('GET')
  expect(response.ok()).toBe(true)
  expect(response.headers()['content-type']).toContain('application/pdf')
  expect(download.suggestedFilename()).toMatch(/\.pdf$/i)
  expect(await download.failure()).toBeNull()
})

test('a missing invoice explains why a tenant link may not work', async ({ page }) => {
  await mockProblemDetails(page, invoiceApi, 404, { title: 'Unknown invoice reference' })
  const [response] = await Promise.all([page.waitForResponse(invoiceApi), page.goto(invoiceUrl)])
  expect(response.status()).toBe(404)
  const message = page.getByRole('main').getByRole('status')
  await expect(message.getByRole('heading', { name: 'Invoice not found' })).toBeVisible()
  await expect(message.getByText('It may not belong to your tenant, or the link may be wrong.')).toBeVisible()
})
