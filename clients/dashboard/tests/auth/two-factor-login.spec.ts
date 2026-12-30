import { randomInt, randomUUID } from 'node:crypto'
import { expect, test, type Page, type Request } from '@playwright/test'
import { fakeJwt, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

function successfulSession(email: string) {
  const iat = Math.floor(Date.now() / 1000)
  const exp = iat + 3600
  return {
    accessToken: fakeJwt({
      sub: TEST_USER.sub,
      email,
      given_name: TEST_USER.firstName,
      family_name: TEST_USER.lastName,
      name: TEST_USER.firstName + ' ' + TEST_USER.lastName,
      tenant: 'acme',
      permissions: [],
      iat,
      exp,
    }),
    refreshToken: 'test-' + randomUUID(),
    accessTokenExpiresAt: new Date(exp * 1000).toISOString(),
    refreshTokenExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
  }
}

async function beginLogin(page: Page, challenge = true) {
  const pair = { email: 'auth+' + randomUUID() + '@example.test', password: randomUUID() }
  const valid = String(randomInt(100000, 1000000))
  const attempts: Request[] = []
  await installShellMocks(page)
  await page.route('**/api/v1/identity/token/issue', route => {
    const request = route.request()
    attempts.push(request)
    if (request.method() !== 'POST') return route.fallback()
    const { twoFactorCode } = request.postDataJSON()
    if (challenge && twoFactorCode !== valid) {
      const code = twoFactorCode === undefined ? 'Identity.TwoFactorRequired' : 'Identity.TwoFactorInvalid'
      return route.fulfill({
        status: 401,
        contentType: 'application/problem+json',
        json: { status: 401, type: 'about:blank', title: 'Authentication challenge', code },
      })
    }
    return route.fulfill({ json: successfulSession(pair.email) })
  })

  await page.goto('/login')
  await page.getByLabel('Tenant', { exact: true }).fill('acme')
  await page.getByLabel('Email', { exact: true }).fill(pair.email)
  await page.getByLabel('Password', { exact: true }).fill(pair.password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()

  return {
    pair,
    valid,
    heading: page.getByRole('heading', { name: 'Two-step verification', exact: true }),
    field: page.getByRole('textbox', { name: 'Authentication code' }),
    submit: page.getByRole('button', { name: 'Verify', exact: true }),
    bodies() {
      return attempts.map(request => {
        expect(request.method()).toBe('POST')
        expect(request.headers().tenant).toBe('acme')
        expect(request.headers()['x-ghayl-app']).toBe('dashboard')
        return request.postDataJSON()
      })
    },
  }
}

async function expectSignedIn(page: Page) {
  await expect(page).not.toHaveURL(/\/login/)
  await expect(page.getByRole('button', { name: 'Open profile menu' })).toBeVisible()
}

test('verification accepts a complete code without persisting the password', async ({ page }) => {
  const { pair, valid, heading, field, submit, bodies } = await beginLogin(page)
  await expect(heading).toBeVisible()
  await expect(field).toBeVisible()
  await expect(field).toBeFocused()
  await expect(field).toHaveAttribute('inputmode', 'numeric')
  await expect(field).toHaveAttribute('autocomplete', 'one-time-code')
  await expect(page.getByRole('alert')).toHaveCount(0)
  await expect(submit).toBeDisabled()
  await field.fill(valid.slice(0, 5))
  await expect(submit).toBeDisabled()
  await field.fill(valid)
  await expect(submit).toBeEnabled()
  await submit.click()
  await expectSignedIn(page)
  expect(bodies()).toStrictEqual([pair, { ...pair, twoFactorCode: valid }])
  const retained = await page.evaluate(value => {
    return [localStorage, sessionStorage].some(storage => JSON.stringify(storage).includes(value))
  }, pair.password)
  expect(retained).toBe(false)
})

test('a rejected code clears the field and permits a successful retry', async ({ page }) => {
  const { pair, valid, heading, field, submit, bodies } = await beginLogin(page)
  const wrong = valid.slice(0, -1) + ((Number(valid.at(-1)) + 1) % 10)
  await expect(heading).toBeVisible()
  await field.fill(wrong)
  await submit.click()
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText("That code didn't work.")
  expect(bodies()).toStrictEqual([pair, { ...pair, twoFactorCode: wrong }])
  await expect(heading).toBeVisible()
  await expect(page).toHaveURL('/login')
  await expect(field).toHaveValue('')

  await field.fill(valid)
  await submit.click()
  await expectSignedIn(page)
  expect(bodies()).toStrictEqual([
    pair,
    { ...pair, twoFactorCode: wrong },
    { ...pair, twoFactorCode: valid },
  ])
})

test('returning from verification preserves only the email in the sign-in form', async ({ page }) => {
  const { field, pair, bodies } = await beginLogin(page)
  await expect(field).toBeVisible()
  await page.getByRole('button', { name: 'Back to sign in' }).click()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  await expect(page.getByLabel('Email', { exact: true })).toHaveValue(pair.email)
  await expect(page.getByLabel('Password', { exact: true })).toHaveValue('')
  await expect(field).toHaveCount(0)
  expect(bodies()).toStrictEqual([pair])
})

test('an unchallenged sign-in uses exactly one email and password request', async ({ page }) => {
  const { pair, bodies } = await beginLogin(page, false)
  await expectSignedIn(page)
  expect(bodies()).toStrictEqual([pair])
})
