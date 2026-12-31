import { expect, test } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

test.use({ locale: 'en-US', viewport: { width: 390, height: 844 } })
test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
})

const start = '2026-01-01T08:00:00Z'

test('the Arabic subscription distinguishes plan and tenant status and requests only the selected usage month', async ({ page }) => {
  await mockJsonResponse(page, '**/api/v1/billing/subscriptions/me', {
    planKey: 'Scale', startUtc: start, endUtc: null, status: 'Suspended',
  })
  await mockJsonResponse(page, '**/api/v1/tenants/me/status', {
    id: TEST_USER.tenant, isActive: true, expiryState: 'InGrace',
    validUpto: '2026-02-28T08:00:00Z', graceEndsUtc: '2026-03-07T08:00:00Z',
  })
  const periods: string[][] = []
  await page.route('**/api/v1/billing/usage**', route => {
    const params = new URL(route.request().url()).searchParams
    periods.push(params.toString().split('&').filter(Boolean).sort())
    return route.fulfill({ json: params.size
      ? [{ resource: 'ApiCalls', usedUnits: 105, limitUnits: 100, overage: 5 }]
      : [] })
  })
  await mockJsonResponse(page, '**/api/v1/billing/invoices/me**', paged([], { pageSize: 5 }))
  await page.goto('/subscription?culture=ar-OM')
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
  const plan = page.getByRole('region', { name: 'الخطة', exact: true })
  await expect(plan.getByText('معلق', { exact: true })).toBeVisible()
  await expect(plan.getByText('دون تاريخ انتهاء')).toBeVisible()
  const validity = page.getByRole('region', { name: 'الصلاحية' })
  await expect(validity.getByText('في فترة السماح', { exact: true })).toBeVisible()
  await expect(validity.getByText('07/03/2026', { exact: true })).toBeVisible()

  const usage = page.getByRole('region', { name: 'الاستخدام حسب المورد' })
  await expect(usage.getByText('لم يُسجل أي استخدام بعد')).toBeVisible()
  const month = usage.getByLabel('الفترة', { exact: true })
  await month.fill('2026-02')
  const meter = usage.getByRole('progressbar', { name: 'ApiCalls' })
  await expect(meter).toHaveAttribute('value', '100')
  await expect(usage.getByText('+5', { exact: true })).toBeVisible()
  expect(periods).toEqual([[], ['periodMonth=2', 'periodYear=2026']])
  await month.fill('')
  await expect(usage.getByText('لم يُسجل أي استخدام بعد')).toBeVisible()
})

test('recent invoices request five records and display each Arabic status or the unknown value', async ({ page }) => {
  const labels = [
    ['Draft', 'مسودة'], ['Issued', 'صادرة'], ['Paid', 'مدفوعة'], ['Void', 'إبطال'], ['OnHold', 'OnHold'],
  ]
  const invoices = labels.map(([status], index) => ({
    id: 'invoice-' + index, invoiceNumber: 'INV-' + index, tenantId: TEST_USER.tenant,
    periodYear: 2026, periodMonth: 1, status, currency: 'OMR', subtotalAmount: 10, createdAtUtc: start,
  }))
  const endpoint = '**/api/v1/billing/invoices/me**'
  await mockJsonResponse(page, endpoint, paged(invoices, { pageSize: 5 }))
  const [request] = await Promise.all([page.waitForRequest(endpoint), page.goto('/subscription?culture=ar-OM')])
  const query = new URL(request.url()).searchParams
  expect(query.get('pageSize')).toBe('5')
  expect(query.get('pageNumber')).toBe('1')
  const recent = page.getByRole('region', { name: 'الفواتير الحديثة' })
  await expect(recent.getByRole('link', { name: 'عرض الكل' })).toHaveAttribute('href', '/invoices')
  for (const [index, [, label]] of labels.entries()) {
    const row = recent.getByRole('row').filter({ hasText: invoices[index].invoiceNumber })
    await expect(row.getByRole('cell', { name: label, exact: true })).toBeVisible()
  }
})

test('Arabic wallet history uses the matching top-up label and preserves unregistered statuses', async ({ page }) => {
  const labels = [
    ['Pending', 'قيد الانتظار'], ['Invoiced', 'مفوترة'], ['Completed', 'مكتمل'],
    ['Rejected', 'مرفوض'], ['Cancelled', 'ملغاة'], ['OnHold', 'OnHold'],
  ]
  const requests = labels.map(([status], index) => ({
    id: 'request-' + index, note: 'Reference-' + index, createdAtUtc: start, amount: 10, currency: 'USD', status,
  }))
  await mockJsonResponse(page, '**/api/v1/billing/wallet/me', { currency: 'USD', balance: 30 })
  await mockJsonResponse(page, '**/api/v1/billing/wallet/topup-requests/me**', paged(requests))
  await page.goto('/wallet?culture=ar-OM')
  const history = page.getByRole('region', { name: 'طلباتي لإضافة الرصيد' })
  for (const [index, [, label]] of labels.entries()) {
    const row = history.getByRole('row').filter({ hasText: requests[index].note })
    await expect(row.getByRole('cell', { name: label, exact: true })).toBeVisible()
  }
})
