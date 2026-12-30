import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

type Wallet = {
  currency: 'OMR' | 'USD'
  balance: number
  supportsCurrencyAwareTopups?: boolean
}

const usd: Wallet = { currency: 'USD', balance: 42.5 }
const omr: Wallet = { currency: 'OMR', balance: 1250.5 }
const requestsPath = '/api/v1/billing/wallet/topup-requests'

async function openWallet(page: Page, wallet: Wallet) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/billing/wallet/me', wallet, { method: 'GET' })

  const requests = wallet.currency === 'USD'
    ? [{ id: 'prior', currency: 'USD', amount: 250, note: 'April budget', status: 'Pending' }]
    : []

  await page.route(`**${requestsPath}/me**`, route => {
    if (route.request().method() !== 'GET') return route.fallback()
    return route.fulfill({ json: paged(requests) })
  })
  await page.route(`**${requestsPath}`, route => {
    if (route.request().method() !== 'POST') return route.fallback()
    const { currency, amount, note } = route.request().postDataJSON()
    requests.unshift({ id: 'new', currency, amount, note, status: 'Pending' })
    return route.fulfill({ json: 'new' })
  })
  await page.goto('/wallet')
}

async function submit(page: Page) {
  const [request] = await Promise.all([
    page.waitForRequest(r => r.method() === 'POST' && new URL(r.url()).pathname === requestsPath),
    page.getByRole('button', { name: 'Request top-up', exact: true }).click(),
  ])
  const body: unknown = request.postDataJSON()
  return body
}

test.describe('Arabic wallet without currency-aware top-ups', () => {
  test.use({ locale: 'ar-OM' })

  test('the rial balance uses a visible LTR currency code and no top-up field', async ({ page }) => {
    await openWallet(page, omr)
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    const balance = page.getByRole('region', { name: 'الرصيد الحالي' }).locator('[data-currency="OMR"]')
    await expect(balance).toBeVisible()
    await expect(balance).toContainText('1,250.500')
    await expect(balance).toHaveAttribute('dir', 'ltr')
    const code = balance.getByText('OMR', { exact: true })
    await expect(code).toBeVisible()
    await expect(code).toHaveCSS('direction', 'ltr')
    await expect(code).toHaveCSS('mask-image', 'none')
    await expect(balance.locator('svg, img, image, [data-omr-symbol]')).toHaveCount(0)
    await expect(page.getByRole('alert')).toContainText('شحن الرصيد بهذه العملة غير متاح')
    await expect(page.locator('#topup-amount')).toHaveCount(0)
  })
})

test.describe('English wallet', () => {
  test.use({ locale: 'en-US' })

  test('a currency-aware wallet submits three decimal places in OMR', async ({ page }) => {
    await openWallet(page, { ...omr, supportsCurrencyAwareTopups: true })
    const amount = page.getByRole('spinbutton', { name: /Amount.*OMR/ })
    await expect(amount).toHaveAttribute('step', '0.001')
    await amount.fill('1.005')
    expect(await submit(page)).toMatchObject({ amount: 1.005, currency: 'OMR' })
    await expect(page.getByRole('cell', { name: 'OMR 1.005', exact: true })).toBeVisible()
  })

  test('the dollar balance and a pending top-up appear separately', async ({ page }) => {
    await openWallet(page, usd)
    await expect(page.getByRole('heading', { name: 'WhatsApp wallet' })).toBeVisible()
    const balance = page.getByRole('region', { name: 'Current balance' })
    await expect(balance.getByText('$42.50', { exact: true })).toBeVisible()
    const pending = page.getByRole('row').filter({ hasText: '$250.00' })
    await expect(pending.getByRole('cell', { name: '$250.00', exact: true })).toBeVisible()
    await expect(pending.getByText('Pending', { exact: true })).toBeVisible()
  })

  test('a USD request keeps the note and appears after the history refresh', async ({ page }) => {
    await openWallet(page, usd)
    const history = page.getByRole('region', { name: 'My top-up requests' })
    await expect(history.getByText('$250.00', { exact: true })).toBeVisible()
    await expect(history.getByText('$100.00', { exact: true })).toHaveCount(0)

    const note = 'Renew clinic appointment reminders'
    await page.getByRole('spinbutton', { name: /Amount.*USD/ }).fill('100')
    await page.getByRole('textbox', { name: 'Note' }).fill(note)
    const [refresh, body] = await Promise.all([
      page.waitForResponse(r =>
        r.request().method() === 'GET' && new URL(r.url()).pathname === `${requestsPath}/me`,
      ),
      submit(page),
    ])
    expect(body).toMatchObject({ amount: 100, currency: 'USD', note })
    expect(refresh.ok()).toBe(true)
    await expect(page.getByText('Top-up requested', { exact: true })).toBeVisible()
    const entry = history.getByRole('row').filter({ hasText: note })
    await expect(entry.getByRole('cell', { name: '$100.00', exact: true })).toBeVisible()
  })
})
