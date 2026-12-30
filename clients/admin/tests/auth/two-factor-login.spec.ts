import { randomInt, randomUUID } from 'node:crypto'
import { expect, test, type Page, type Request } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { fakeJwt, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PROFILE, installAdminShellMocks } from '../helpers/shell-mocks'

async function startLogin(page: Page, challenge: boolean) {
  const attempt = {
    email: `operator-${randomUUID()}@example.test`,
    password: `T4!${randomUUID()}`,
  }
  const valid = String(randomInt(100000, 999999))
  const requests: Request[] = []
  await installAdminShellMocks(page, [])
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...ADMIN_PROFILE, email: attempt.email })
  await page.route('**/api/v1/identity/token/issue', route => {
    const request = route.request()
    requests.push(request)
    const submitted = request.postDataJSON().twoFactorCode
    if (challenge && submitted !== valid) {
      const code = submitted === undefined ? 'Identity.TwoFactorRequired' : 'Identity.TwoFactorInvalid'
      return route.fulfill({
        status: 401,
        contentType: 'application/problem+json',
        json: { type: 'about:blank', title: 'Unauthorized', status: 401, code },
      })
    }
    const iat = Math.floor(Date.now() / 1000)
    return route.fulfill({
      json: {
        accessToken: fakeJwt({
          sub: TEST_USER.sub,
          email: attempt.email,
          tenant: 'root',
          given_name: TEST_USER.firstName,
          family_name: TEST_USER.lastName,
          name: `${TEST_USER.firstName} ${TEST_USER.lastName}`,
          permissions: [],
          iat,
          exp: iat + 3600,
        }),
        refreshToken: `fixture-${randomUUID()}`,
        accessTokenExpiresAt: new Date((iat + 3600) * 1000).toISOString(),
        refreshTokenExpiresAt: new Date((iat + 86400) * 1000).toISOString(),
      },
    })
  })
  await page.goto('/login')
  await page.getByLabel('Email', { exact: true }).fill(attempt.email)
  await page.getByLabel('Password', { exact: true }).fill(attempt.password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()

  function expectRequests(...codes: string[]) {
    const expected = [attempt, ...codes.map(twoFactorCode => ({ ...attempt, twoFactorCode }))]
    expect(requests).toHaveLength(expected.length)
    for (const [index, request] of requests.entries()) {
      expect(request.method()).toBe('POST')
      expect(request.headers().tenant).toBe('root')
      expect(request.headers()['x-ghayl-app']).toBe('admin')
      expect(request.postDataJSON()).toStrictEqual(expected[index])
    }
  }

  async function expectPasswordAbsent() {
    const persisted = await page.evaluate(
      password => [localStorage, sessionStorage].some(store => JSON.stringify(store).includes(password)),
      attempt.password,
    )
    expect(persisted).toBe(false)
  }

  const field = page.getByLabel('Authentication code', { exact: true })
  const verify = page.getByRole('button', { name: 'Verify', exact: true })
  const heading = page.getByRole('heading', { name: 'Two-step verification', exact: true })
  if (challenge) {
    await expect(heading).toBeVisible()
    await expect(field).toBeVisible()
    expectRequests()
    await expectPasswordAbsent()
  }
  return { email: attempt.email, valid, field, verify, heading, expectRequests, expectPasswordAbsent }
}

async function expectSignedIn(page: Page) {
  await expect(page).not.toHaveURL(/\/login/)
  await expect(page.getByRole('heading', { name: /Overview/ })).toBeVisible()
}

test('a complete verification code resubmits the original pair exactly once', async ({ page }) => {
  const login = await startLogin(page, true)
  await expect(login.field).toBeFocused()
  await expect(login.field).toHaveAttribute('inputmode', 'numeric')
  await expect(login.field).toHaveAttribute('autocomplete', 'one-time-code')
  await expect(page.getByRole('alert')).toHaveCount(0)
  await expect(login.verify).toBeDisabled()
  await login.field.fill(login.valid.slice(0, 5))
  await expect(login.verify).toBeDisabled()
  await login.field.fill(login.valid)
  await expect(login.verify).toBeEnabled()
  await login.verify.click()
  await expectSignedIn(page)
  login.expectRequests(login.valid)
  await login.expectPasswordAbsent()
})

test('a failed code is cleared and a new attempt can finish signing in', async ({ page }) => {
  const login = await startLogin(page, true)
  const invalid = String(Number(login.valid) + 1)
  await login.field.fill(invalid)
  await login.verify.click()
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText("That code didn't work.")
  await expect(login.heading).toBeVisible()
  await expect(page).toHaveURL('/login')
  await expect(login.field).toHaveValue('')
  login.expectRequests(invalid)
  await login.field.fill(login.valid)
  await login.verify.click()
  await expectSignedIn(page)
  login.expectRequests(invalid, login.valid)
  await login.expectPasswordAbsent()
})

test('back keeps the operator address and removes both the code and password', async ({ page }) => {
  const login = await startLogin(page, true)
  await page.getByRole('button', { name: 'Back to sign in', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  await expect(page.getByLabel('Email', { exact: true })).toHaveValue(login.email)
  await expect(page.getByLabel('Password', { exact: true })).toHaveValue('')
  await expect(login.field).toHaveCount(0)
  login.expectRequests()
  await login.expectPasswordAbsent()
})

test('an operator without a challenge signs in with a single credential pair', async ({ page }) => {
  const login = await startLogin(page, false)
  await expectSignedIn(page)
  login.expectRequests()
  await login.expectPasswordAbsent()
})
