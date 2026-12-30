import { expect, test } from '@playwright/test'
import { fakeJwt, seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const formatModule = '/src/lib/format.ts'
const profileMenu = 'Open profile menu'

test.use({ timezoneId: 'UTC' })

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/tenants/**', paged([]))
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [])
  await mockJsonResponse(page, '**/api/v1/billing/invoices**', paged([]))
})

test('explicit locale controls currency, numeric grouping and dates, including invalid inputs', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByRole('button', { name: profileMenu, exact: true })).toBeVisible()

  const result = await page.evaluate(async path => {
    const { formatCurrency, formatNumber, formatDate } = await import(path)
    const january = '2026-01-18T12:00:00Z'
    return {
      brl: formatCurrency(1234.5, 'BRL', 'pt-BR'),
      brlInEnglish: formatCurrency(1234.5, 'BRL', 'en-US'),
      brazil: formatNumber(1234567.89, 'pt-BR'),
      us: formatNumber(1234567.89, 'en-US'),
      dateBR: formatDate(january, 'pt-BR'),
      dateUS: formatDate(january, 'en-US'),
      absent: formatDate(null),
      invalid: formatDate('no-such-date'),
      unknown: formatCurrency(10, 'NOTACUR'),
    }
  }, formatModule)

  expect(result.brl).toContain('R$')
  expect(result.brl).toContain('1.234,50')
  expect(result.brlInEnglish).toContain('1,234.50')
  expect(result.brazil).toBe('1.234.567,89')
  expect(result.us).toBe('1,234,567.89')
  expect(result.dateBR).toBe('18 de jan. de 2026')
  expect(result.dateUS).toBe('Jan 18, 2026')
  expect(result.dateBR).not.toBe(result.dateUS)
  expect(result.absent).toBe('—')
  expect(result.invalid).toBe('no-such-date')
  expect(result.unknown).toBe('10.00 NOTACUR')
})

test('Omani Arabic supplies the default locale with Latin digits', async ({ page }) => {
  await page.goto('/?culture=ar-OM')
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  const result = await page.evaluate(async path => {
    const { formatNumber, formatDate } = await import(path)
    return [formatNumber(1234567.89), formatDate('2026-01-18T12:00:00Z')]
  }, formatModule)
  expect(result).toEqual(['1,234,567.89', '18/01/2026'])
})

test('tenant total renders with the same grouping in both Arabic messages', async ({ page }) => {
  await mockJsonResponse(page, '**/api/v1/tenants/**', paged([], { totalCount: 1234 }), { method: 'GET' })
  await page.goto('/tenants?culture=ar-OM')
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  await expect(page.getByText('1,234 مؤسسة', { exact: true })).toBeVisible()
  await expect(page.getByText('1,234 مؤسسة مسجلة على هذه المنصة.', { exact: true })).toBeVisible()
})

test('an already loaded invoice changes date format without a second request', async ({ page }) => {
  const invoice = {
    id: 'inv-may', invoiceNumber: 'INV-26-502',
    tenantId: 'sample', currency: 'OMR', status: 'Issued',
    periodYear: 2026, periodMonth: 5,
    createdAtUtc: '2026-05-01T12:00:00Z', dueAtUtc: '2026-05-31T12:00:00Z',
    subtotalAmount: 83.25,
  }
  let reads = 0
  await page.route('**/api/v1/billing/invoices**', route => {
    if (route.request().method() !== 'GET') return route.fallback()
    reads++
    return route.fulfill({ json: paged([invoice]) })
  })
  let locale = 'en-US'
  await page.route('**/api/v1/identity/profile', route => {
    if (route.request().method() === 'PUT') locale = route.request().postDataJSON().locale
    return route.fulfill({
      json: { ...ADMIN_PROFILE, locale },
      headers: { ETag: '"invoice-reader"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  const iat = Math.floor(Date.now() / 1000)
  await mockJsonResponse(page, '**/api/v1/identity/token/refresh', {
    token: fakeJwt({ ...TEST_USER, permissions: ADMIN_PERMS, iat, exp: iat + 3600 }),
    refreshToken: 'format-test-renewal',
    refreshTokenExpiryTime: new Date(Date.now() + 86_400_000).toISOString(),
  }, { method: 'POST' })
  await page.goto('/billing/invoices')
  await expect(page.getByRole('button', { name: profileMenu })).toBeVisible()
  const row = page.getByRole('row').filter({ hasText: invoice.invoiceNumber })
  await expect(row.getByText(invoice.invoiceNumber, { exact: true })).toBeVisible()
  await expect(row).not.toContainText('NaN')
  await expect(row).toContainText('83.25')
  await expect(row.getByText('May 01, 2026', { exact: true })).toBeVisible()
  const table = await page.getByRole('table').elementHandle()
  await page.getByRole('button', { name: profileMenu }).click()
  await page.getByRole('menuitem', { name: 'العربية (عُمان)' }).click()
  await expect(page.getByRole('menu').getByText('اللغة', { exact: true })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(row.getByText('01/05/2026', { exact: true })).toBeVisible()
  expect(await table.evaluate(node => node.isConnected)).toBe(true)
  await expect(page.getByRole('table')).not.toContainText('May')
  await expect(row).not.toContainText('NaN')
  expect(reads).toBe(1)
})
