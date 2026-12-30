import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { installShellMocks } from '../helpers/shell-mocks'

const issue = '**/api/v1/identity/token/issue'
const arabicUrl = '/login?culture=ar-OM'
const demoLabel = 'Sign in with a demo account'

async function openLogin(page: Page, demoMode = false, url = '/login') {
  await installShellMocks(page)
  await mockJsonResponse(page, '**/config.json', {
    apiBase: '',
    defaultTenant: 'root',
    defaultLanguage: 'en-US',
    demoMode,
  })
  await page.goto(url)
}

function form(page: Page, arabic = false) {
  return {
    tenant: page.getByLabel(arabic ? 'المؤسسة' : 'Tenant', { exact: true }),
    email: page.getByLabel(arabic ? 'البريد الإلكتروني' : 'Email', { exact: true }),
    password: page.getByLabel(arabic ? 'كلمة المرور' : 'Password', { exact: true }),
    submit: page.getByRole('button', { name: arabic ? 'تسجيل الدخول' : 'Sign in', exact: true }),
  }
}

async function fillForm(page: Page, arabic = false) {
  const fields = form(page, arabic)
  const email = 'sign-in+' + randomUUID() + '@example.test'
  const password = randomUUID()
  await fields.tenant.fill('acme')
  await fields.email.fill(email)
  await fields.password.fill(password)
  return { email, password }
}

async function openDemo(page: Page) {
  await openLogin(page, true)
  await page.getByRole('button', { name: demoLabel }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  return dialog
}

test('the standard login page identifies the product and invites sign-in', async ({ page }) => {
  await openLogin(page)
  await expect(page.getByRole('img', { name: 'GhaylStack', exact: true })).toBeVisible()
  await expect(page.getByText('.NET 11 Starter Kit', { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  await expect(page.getByText('Sign in to your account', { exact: true })).toBeVisible()
})

test('the account fields are labelled and password recovery is reachable', async ({ page }) => {
  await openLogin(page)
  const { tenant, email, password } = form(page)
  await expect(tenant).toBeVisible()
  await expect(email).toBeVisible()
  await expect(password).toBeVisible()
  const recovery = page.getByRole('link', { name: 'Forgot?' })
  await expect(recovery).toBeVisible()
  await expect(recovery).toHaveAttribute('href', '/forgot-password')
})

test('the password visibility button reveals and masks the same field', async ({ page }) => {
  await openLogin(page)
  const { password } = form(page)
  await password.fill(randomUUID())
  await expect(password).toHaveAttribute('type', 'password')
  await page.getByRole('button', { name: 'Show password' }).click()
  await expect(password).toHaveAttribute('type', 'text')
  await page.getByRole('button', { name: 'Hide password' }).click()
  await expect(password).toHaveAttribute('type', 'password')
})

test('sign-in is disabled until the required fields are filled', async ({ page }) => {
  await openLogin(page)
  const { email, tenant, password, submit } = form(page)
  await expect(submit).toBeDisabled()
  await tenant.fill('acme')
  await email.fill('ready+' + randomUUID() + '@example.test')
  await expect(submit).toBeDisabled()
  await password.fill(randomUUID())
  await expect(submit).toBeEnabled()
})

test('manual sign-in sends the entered credentials in the selected tenant', async ({ page }) => {
  await openLogin(page)
  await mockProblemDetails(page, issue, 401, { detail: 'Synthetic sign-in refused.' })
  const entered = await fillForm(page)
  const [request] = await Promise.all([page.waitForRequest(issue), form(page).submit.click()])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toEqual(entered)
  expect(request.headers().tenant).toBe('acme')
})

test('a refused login exposes the service detail on the welcome page', async ({ page }) => {
  await openLogin(page)
  const detail = 'Invalid email or password.'
  await mockProblemDetails(page, issue, 401, { detail })
  await fillForm(page)
  await form(page).submit.click()
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
})

test('a disabled demo removes the demo sign-in action', async ({ page }) => {
  await openLogin(page)
  await expect(form(page).submit).toBeVisible()
  await expect(page.getByRole('button', { name: /demo/i, includeHidden: true })).toHaveCount(0)
})

test('the live demo role chooser exposes three tenant buttons', async ({ page }) => {
  const dialog = await openDemo(page)
  await expect(dialog.getByRole('heading', { name: 'Step into any role.', exact: true })).toBeVisible()
  await expect(dialog.getByText('Live demo', { exact: true })).toBeVisible()
  for (const name of ['Root', 'Acme Corp', 'Globex']) {
    await expect(dialog.getByRole('button', { name, exact: true })).toBeVisible()
  }
})

test('switching from Root to Acme replaces the restricted account with selectable users', async ({ page }) => {
  const dialog = await openDemo(page)
  const root = dialog.getByRole('button', { name: /admin@root\.com/ })
  const alice = dialog.getByRole('button', { name: /Alice Nguyen alice@acme\.com/ })
  await dialog.getByRole('button', { name: 'Root', exact: true }).click()
  await expect(root).toBeVisible()
  await expect(root).toBeDisabled()
  await expect(dialog.getByText('Use the admin console for this account.', { exact: false })).toBeVisible()
  await expect(alice).toHaveCount(0)

  await dialog.getByRole('button', { name: 'Acme Corp', exact: true }).click()
  await expect(root).toHaveCount(0)
  await expect(alice).toBeVisible()
  await expect(alice).toBeEnabled()
  await expect(dialog.getByRole('button', { name: /admin@acme\.com/ })).toBeVisible()
})

test('choosing an Acme demo user immediately posts that identity', async ({ page }) => {
  const dialog = await openDemo(page)
  await mockProblemDetails(page, issue, 401, { detail: 'Synthetic demo response.' })
  await dialog.getByRole('button', { name: 'Acme Corp', exact: true }).click()
  const [request] = await Promise.all([
    page.waitForRequest(issue),
    dialog.getByRole('button', { name: /Alice Nguyen alice@acme\.com/ }).click(),
  ])
  // Only inspect the visible account label and tenant, never the demo password.
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON().email).toBe('alice@acme.com')
  expect(request.headers().tenant).toBe('acme')
})

const fallback = 'فشل تسجيل الدخول'
const localized = 'خدمة تسجيل الدخول غير متاحة مؤقتًا. حاول مرة أخرى لاحقًا.'
for (const scenario of [
  { cause: 'network interruption', expected: fallback },
  { cause: 'plain-text 502', expected: fallback },
  { cause: 'localized 503', expected: localized },
]) {
  test('Arabic sign-in keeps its accessible error and URL after ' + scenario.cause, async ({ page }) => {
    await openLogin(page, false, arabicUrl)
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    if (scenario.cause === 'network interruption') {
      await page.route(issue, route => route.abort('failed'))
    } else if (scenario.cause === 'plain-text 502') {
      await page.route(issue, route =>
        route.fulfill({ status: 502, contentType: 'text/plain', body: 'Bad Gateway' }),
      )
    } else {
      await mockProblemDetails(page, issue, 503, { detail: localized })
    }

    await fillForm(page, true)
    const [request] = await Promise.all([page.waitForRequest(issue), form(page, true).submit.click()])
    expect(request.method()).toBe('POST')
    const alert = page.getByRole('alert')
    await expect(alert).toBeVisible()
    await expect(alert).toHaveText(scenario.expected)
    await expect(alert).toHaveAttribute('id', 'login-error')
    await expect(page.locator('form')).toHaveAttribute('aria-describedby', 'login-error')
    await expect(page).toHaveURL(arabicUrl)
  })
}
