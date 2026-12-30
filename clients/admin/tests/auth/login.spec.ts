import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockProblemDetails } from '../helpers/api-mocks'

const issue = '**/api/v1/identity/token/issue'

async function signIn(page: Page, arabic = false) {
  const email = `operator-${randomUUID()}@example.test`
  const password = `M7!${randomUUID()}`
  await page.getByLabel(arabic ? 'البريد الإلكتروني' : 'Email', { exact: true }).fill(email)
  await page.getByLabel(arabic ? 'كلمة المرور' : 'Password', { exact: true }).fill(password)
  const [request] = await Promise.all([
    page.waitForRequest(issue),
    page.getByRole('button', { name: arabic ? 'تسجيل الدخول' : 'Sign in', exact: true }).click(),
  ])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toEqual({ email, password })
  expect(request.headers()['x-ghayl-app']).toBe('admin')
  expect(request.headers().tenant).toBe('root')
}

test('the operator form identifies the platform and labels every sign-in control', async ({ page }) => {
  await page.goto('/login')
  await expect(page.getByRole('img', { name: 'GhaylStack', exact: true })).toBeVisible()
  await expect(page.getByText('ghaylstack', { exact: true })).toBeVisible()
  await expect(page.getByText('Platform Admin', { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  for (const label of ['Tenant', 'Email', 'Password']) {
    await expect(page.getByLabel(label, { exact: true })).toBeVisible()
  }
  await expect(page.getByRole('button', { name: 'Sign in', exact: true })).toBeVisible()
  const forgot = page.getByRole('link', { name: 'Forgot?', exact: true })
  await expect(forgot).toBeVisible()
  await expect(forgot).toHaveAttribute('href', '/forgot-password')
})

test('a manual request sends the entered pair and root admin headers', async ({ page }) => {
  await mockProblemDetails(page, issue, 401, { detail: 'Test sign-in declined.' })
  await page.goto('/login')
  await signIn(page)
})

test('a credentials problem stays on sign-in and displays its detail', async ({ page }) => {
  const detail = 'Invalid credentials for this operator.'
  await mockProblemDetails(page, issue, 401, { title: 'Unauthorized', detail })
  await page.goto('/login')
  await signIn(page)
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await expect(page).toHaveURL('/login')
})

test('selecting the displayed development administrator immediately submits for root', async ({ page }) => {
  await mockProblemDetails(page, issue, 401, { detail: 'Local demo request recorded.' })
  await page.goto('/login')
  await page.getByRole('button', { name: /demo/i }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  const account = dialog.getByRole('button', { name: /SuperAdmin/ })
  await expect(account).toBeVisible()
  const email = 'superadmin@root.com'
  await expect(account).toContainText(email)
  const [request] = await Promise.all([page.waitForRequest(issue), account.click()])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON().email).toBe(email)
  expect(request.headers().tenant).toBe('root')
})

const localizedDetail = 'خدمة تسجيل الدخول غير متاحة مؤقتًا.'
const fallback = 'فشل تسجيل الدخول'

for (const scenario of ['transport failure', 'plain-text 502', 'localized 503'] as const) {
  test(`Arabic login associates the alert with its form after a ${scenario}`, async ({ page }) => {
    if (scenario === 'transport failure') {
      await page.route(issue, route => route.abort('failed'))
    } else if (scenario === 'plain-text 502') {
      await page.route(issue, route => route.fulfill({
        status: 502, contentType: 'text/plain', body: 'Bad gateway',
      }))
    } else {
      await mockProblemDetails(page, issue, 503, { detail: localizedDetail })
    }
    const path = '/login?culture=ar-OM'
    await page.goto(path)
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    await signIn(page, true)
    const alert = page.getByRole('alert')
    await expect(alert).toBeVisible()
    await expect(alert).toHaveText(scenario === 'localized 503' ? localizedDetail : fallback)
    await expect(alert).toHaveAttribute('id', 'login-error')
    await expect(page.locator('form')).toHaveAttribute('aria-describedby', 'login-error')
    await expect(page).toHaveURL(path)
  })
}
