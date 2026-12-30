import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const view = 'Permissions.Reporting.View'
const download = 'Permissions.Reporting.Export'
const reports = '**/api/v1/reports'
const preview = `${reports}/billing/preview`
const csv = `${reports}/billing/export/csv`
const definition = {
  id: 'billing',
  name: 'Billing ledger',
  description: 'Invoice amounts in USD',
  columns: [{ key: 'amount', label: 'Amount', type: 'number' }],
  formats: ['csv', 'pdf', 'xlsx', 'print'],
  filters: ['from', 'to'],
  maxPreviewSize: 25,
  maxExportRows: 2000,
  permissions: [view],
}

async function prepare(
  page: Page,
  language: 'en-US' | 'ar-OM',
  theme: 'light' | 'dark',
  rights = [view, download],
) {
  await seedAuthedSession(page, TEST_USER)
  await page.addInitScript(({ language, theme }) => {
    localStorage.setItem('GhaylStack.dashboard.lng', language)
    localStorage.setItem('GhaylStack.theme', theme)
  }, { language, theme })
  await installShellMocks(page, rights)
  await mockJsonResponse(page, reports, [definition], { method: 'GET' })
}

test('the billing export uses the freshly previewed filter and omits pagination', async ({ page }) => {
  await prepare(page, 'en-US', 'light')
  await mockJsonResponse(page, preview, {
    rows: [[25]],
    totalCount: 1,
    totals: [{ label: 'USD', value: 25 }],
  }, { method: 'POST' })
  await page.route(csv, route => route.fulfill({ contentType: 'text/csv', body: 'Amount\r\n25\r\n' }))

  await page.goto('/reports')
  const search = page.getByRole('searchbox', { name: 'Find a report' })
  await search.fill('unlisted inventory')
  await expect(page.getByRole('heading', { name: 'No matching reports are available.' })).toBeVisible()
  await expect(page.getByRole('button', { name: definition.name })).toHaveCount(0)
  await search.fill('billing')
  await page.getByRole('button', { name: definition.name }).click()
  const ledger = page.getByRole('region', { name: definition.name })
  await expect(ledger.getByText('USD 25', { exact: true })).toBeVisible()
  await expect(ledger.getByRole('cell', { name: '25', exact: true })).toBeVisible()

  const exportCsv = ledger.getByRole('button', { name: 'Download CSV' })
  await expect(exportCsv).toBeEnabled()
  const from = '2031-01-01'
  await ledger.getByRole('textbox', { name: 'From', exact: true }).fill(from)
  await expect(exportCsv).toBeDisabled()
  const previewRequest = page.waitForRequest(preview)
  await ledger.getByRole('button', { name: 'Preview', exact: true }).click()
  const refresh = await previewRequest
  expect(refresh.method()).toBe('POST')
  expect(refresh.postDataJSON()).toStrictEqual({ from, page: 1, pageSize: 25 })
  await expect(exportCsv).toBeEnabled()

  const fileRequest = page.waitForRequest(csv)
  const file = page.waitForEvent('download')
  await exportCsv.click()
  const request = await fileRequest
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toStrictEqual({ from })
  const result = await file
  expect(result.suggestedFilename()).toBe('billing.csv')
  expect(await result.failure()).toBeNull()
})

test('the dark Arabic view shows an empty preview without PDF export for a viewer', async ({ page }) => {
  await prepare(page, 'ar-OM', 'dark', [view])
  await mockJsonResponse(page, preview, { rows: [], totalCount: 0, totals: [] }, { method: 'POST' })

  await page.goto('/reports')
  const root = page.locator('html')
  await expect(root).toHaveAttribute('dir', 'rtl')
  await expect(root).toHaveClass(/\bdark\b/)
  await expect(page.getByRole('heading', { name: 'مركز التقارير', exact: true })).toBeVisible()
  await expect(page.getByText('عدد الصفوف · 0', { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'لا توجد سجلات تطابق عوامل التصفية.' })).toBeVisible()
  await expect(page.getByRole('button', { name: /PDF/i })).toHaveCount(0)
})

test('a denied preview retains Arabic in light mode and removes PDF export', async ({ page }) => {
  await prepare(page, 'ar-OM', 'light')
  await mockProblemDetails(page, preview, 403, { detail: 'تغيّرت صلاحية الوصول إلى التقرير.' })

  await page.goto('/reports')
  const notice = page.getByRole('alert')
  await expect(notice).toBeVisible()
  await expect(notice).toContainText(/تغيّرت صلاحية الوصول إلى التقرير|403|لا تملك صلاحية الوصول إلى هذه الصفحة/)
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  await expect(page.locator('html')).not.toHaveClass(/\bdark\b/)
  await expect(page.getByRole('button', { name: /PDF/i })).toHaveCount(0)
})
