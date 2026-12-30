import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { fakeJwt, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const refresh = '**/api/v1/identity/token/refresh'
const admin = 'GhaylStack.admin'

function session(exp: number) {
  const { sub, email, firstName, lastName, tenant } = TEST_USER
  const token = fakeJwt({
    sub, email, tenant,
    given_name: firstName,
    family_name: lastName,
    name: `${firstName} ${lastName}`,
    permissions: [],
    iat: exp - 3600,
    exp,
  })
  return { token, refreshToken: `fixture-${randomUUID()}` }
}

async function storePair(page: Page, scope: string, pair: ReturnType<typeof session>) {
  await page.addInitScript(({ scope, pair }) => {
    // A subsequent document load must not undo a refresh or a storage clear.
    const initialized = `${scope}.fixture-initialized`
    if (sessionStorage.getItem(initialized)) return
    sessionStorage.setItem(initialized, 'yes')
    localStorage.setItem(`${scope}.accessToken`, pair.token)
    localStorage.setItem(`${scope}.refreshToken`, pair.refreshToken)
    localStorage.setItem(`${scope}.tenant`, 'root')
  }, { scope, pair })
}

function readPair(page: Page, scope: string) {
  return page.evaluate(key => ({
    token: localStorage.getItem(`${key}.accessToken`),
    refreshToken: localStorage.getItem(`${key}.refreshToken`),
  }), scope)
}

async function restoreExpiredSession(page: Page) {
  const expired = session(Math.floor(Date.now() / 1000) - 3600)
  await storePair(page, admin, expired)
  await installAdminShellMocks(page, [])
  const [request] = await Promise.all([page.waitForRequest(refresh), page.goto('/')])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toMatchObject(expired)
}

test('a rejected startup renewal returns the operator to sign-in', async ({ page }) => {
  await mockProblemDetails(page, refresh, 401, { detail: 'The session has expired.' })
  await restoreExpiredSession(page)
  await expect(page).toHaveURL(/\/login(?:\?|$)/)
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
})

test('successful renewal replaces both stored values and opens the shell', async ({ page }) => {
  const renewed = session(Math.floor(Date.now() / 1000) + 3600)
  await mockJsonResponse(page, refresh, {
    ...renewed,
    refreshTokenExpiryTime: new Date(Date.now() + 86400000).toISOString(),
  }, { method: 'POST' })
  await restoreExpiredSession(page)
  await expect.poll(() => readPair(page, admin)).toEqual(renewed)
  await expect(page.getByRole('heading', { name: /Overview/ })).toBeVisible()
  await expect(page).not.toHaveURL(/\/login/)
})

test('sign-in leaves a different project’s same-origin session untouched', async ({ page }) => {
  const other = 'ExampleProject.admin'
  const original = session(Math.floor(Date.now() / 1000) + 3600)
  await storePair(page, other, original)
  await page.goto('/login')
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  await expect(page).toHaveURL('/login')
  expect(await readPair(page, other)).toEqual(original)
  expect(await readPair(page, admin)).toEqual({ token: null, refreshToken: null })
})

test('a denied storage read still reaches a usable sign-in page', async ({ page }) => {
  await page.addInitScript(scope => {
    const read = Storage.prototype.getItem
    Storage.prototype.getItem = function (key) {
      if (this === localStorage && key.startsWith(scope)) {
        sessionStorage.setItem('read-denied', 'yes')
        throw new DOMException('Storage unavailable in this fixture', 'SecurityError')
      }
      return read.call(this, key)
    }
  }, admin + '.')
  await page.goto('/')
  await expect(page).toHaveURL(/\/login(?:\?|$)/)
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  expect(await page.evaluate(() => sessionStorage.getItem('read-denied'))).toBe('yes')
})
