import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { ACCESS_KEY, fakeJwt, REFRESH_KEY, TENANT_KEY, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const refresh = '**/api/v1/identity/token/refresh'

function session(expired: boolean) {
  const now = Math.floor(Date.now() / 1000)
  const exp = expired ? now - 3600 : now + 3600
  const token = fakeJwt({
    sub: TEST_USER.sub,
    email: TEST_USER.email,
    name: TEST_USER.firstName + ' ' + TEST_USER.lastName,
    given_name: TEST_USER.firstName,
    family_name: TEST_USER.lastName,
    tenant: TEST_USER.tenant,
    permissions: [],
    iat: exp - 3600,
    exp,
  })
  return {
    token,
    refreshToken: 'marker-' + randomUUID(),
    refreshTokenExpiryTime: new Date(Date.now() + 86_400_000).toISOString(),
  }
}

async function storeOnce(page: Page, entries: Record<string, string>) {
  // A same-origin blank page seeds storage once. Redirects cannot reseed cleared values.
  await page.route('**/session-fixture.html', route =>
    route.fulfill({ contentType: 'text/html', body: '<!doctype html><title>Fixture</title>' }),
  )
  await page.goto('/session-fixture.html')
  await page.evaluate(items => {
    for (const [name, value] of Object.entries(items)) localStorage.setItem(name, value)
  }, entries)
}

async function readPair(page: Page, access = ACCESS_KEY, refreshKey = REFRESH_KEY) {
  return page.evaluate(keys => {
    return [localStorage.getItem(keys.access), localStorage.getItem(keys.refreshKey)]
  }, { access, refreshKey })
}

async function startExpired(page: Page) {
  const previous = session(true)
  await storeOnce(page, {
    [ACCESS_KEY]: previous.token,
    [REFRESH_KEY]: previous.refreshToken,
    [TENANT_KEY]: TEST_USER.tenant,
  })
  const [request] = await Promise.all([page.waitForRequest(refresh), page.goto('/')])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toMatchObject({
    token: previous.token,
    refreshToken: previous.refreshToken,
  })
}

test.beforeEach(async ({ page }) => {
  await installShellMocks(page)
})

test('a failed startup renewal returns the user to sign-in', async ({ page }) => {
  await mockProblemDetails(page, refresh, 401, { detail: 'This session cannot be renewed.' })
  await startExpired(page)
  await expect(page).toHaveURL('/login')
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
})

test('a successful startup renewal replaces both values and restores the dashboard', async ({ page }) => {
  const replacement = session(false)
  await mockJsonResponse(page, refresh, replacement, { method: 'POST' })
  await startExpired(page)
  await expect.poll(() => readPair(page)).toEqual([replacement.token, replacement.refreshToken])
  await expect(page.getByRole('button', { name: 'Open profile menu' })).toBeVisible()
  await expect(page).not.toHaveURL(/\/login/)
})

test('sign-in leaves another project’s same-origin storage intact', async ({ page }) => {
  const accessKey = 'SampleProject.dashboard.accessToken'
  const refreshKey = 'SampleProject.dashboard.refreshToken'
  const other = session(false)
  await storeOnce(page, { [accessKey]: other.token, [refreshKey]: other.refreshToken })
  await page.goto('/login')
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  await expect(page).toHaveURL('/login')
  expect(await readPair(page, accessKey, refreshKey)).toEqual([other.token, other.refreshToken])
  expect(await readPair(page)).toEqual([null, null])
})

test('a storage read exception still allows the user to reach sign-in', async ({ page }) => {
  await page.addInitScript(key => {
    const read = Storage.prototype.getItem
    Storage.prototype.getItem = function (name) {
      if (this === localStorage && name === key) {
        Object.assign(window, { fixtureReadDenied: true })
        throw new DOMException('Storage blocked by test', 'SecurityError')
      }
      return read.call(this, name)
    }
  }, ACCESS_KEY)
  await page.goto('/')
  await expect(page).toHaveURL('/login')
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  expect(await page.evaluate(() => 'fixtureReadDenied' in window)).toBe(true)
})
