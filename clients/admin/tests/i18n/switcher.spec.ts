import { expect, test, type Page } from '@playwright/test'
import { fakeJwt, seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const profile = '/api/v1/identity/profile'
const refresh = '/api/v1/identity/token/refresh'
const arabic = 'العربية (عُمان)'
const english = 'English (US)'
// Distinct from the shell claims so a save assembled from the wrong source fails.
const names = { firstName: 'Rima', lastName: 'Haddad' }

type SavedProfile = {
  firstName: string
  lastName: string
  locale: string
  phoneNumber: string | null
}
type Scenario = {
  phoneNumber?: string | null
  readGate?: Promise<void>
  refreshGate?: Promise<void>
  refreshStatus?: 401
  saveStatus?: 500
}

function pauseResponse() {
  let release!: () => void
  const pending = new Promise<void>(resolve => { release = resolve })
  return { pending, release }
}

async function openMenu(page: Page, scenario: Scenario = {}) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/tenants/**', paged([]))
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [])
  await mockJsonResponse(page, '**/api/v1/billing/invoices**', paged([]))
  await page.addInitScript(() => localStorage.setItem('GhaylStack.admin.lng', 'en-US'))

  const writes: SavedProfile[] = []
  let locale = 'en-US'
  const counters = { reads: 0, refreshes: 0, loginVisits: 0 }
  page.on('framenavigated', frame => {
    if (frame === page.mainFrame() && new URL(frame.url()).pathname === '/login') counters.loginVisits++
  })

  await page.route('**' + profile, async route => {
    const request = route.request()
    if (request.method() === 'GET') {
      counters.reads++
      await scenario.readGate
    } else if (request.method() === 'PUT') {
      const body: SavedProfile = request.postDataJSON()
      writes.push(body)
      if (scenario.saveStatus) return route.fulfill({ status: scenario.saveStatus, json: { title: 'Save failed' } })
      locale = body.locale
    } else return route.abort()

    const phoneNumber = scenario.phoneNumber === undefined ? '' : scenario.phoneNumber
    return route.fulfill({
      json: { ...ADMIN_PROFILE, ...names, locale, phoneNumber },
      headers: { ETag: '"profile-' + writes.length + '"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  await page.route('**' + refresh, async route => {
    if (route.request().method() !== 'POST') return route.abort()
    counters.refreshes++
    await scenario.refreshGate
    if (scenario.refreshStatus) return route.fulfill({ status: scenario.refreshStatus, json: {} })
    const iat = Math.floor(Date.now() / 1000)
    return route.fulfill({ json: {
      token: fakeJwt({
        sub: TEST_USER.sub, tenant: TEST_USER.tenant, email: TEST_USER.email,
        given_name: names.firstName, family_name: names.lastName, name: names.firstName + ' ' + names.lastName,
        permissions: ADMIN_PERMS, locale, iat, exp: iat + 3600,
      }),
      refreshToken: 'inert-renewal-' + counters.refreshes,
      refreshTokenExpiryTime: new Date(Date.now() + 86_400_000).toISOString(),
    } })
  })

  await page.goto('/')
  await page.getByRole('button', { name: 'Open profile menu', exact: true }).click()
  await expect(language(page, 'Language')).toBeVisible()
  return { counters, writes }
}

function language(page: Page, name: 'Language' | 'اللغة') {
  return page.getByRole('menu').getByText(name, { exact: true })
}

function select(page: Page, name: string) {
  return page.getByRole('menu').getByRole('menuitem', { name, exact: true }).click()
}

function refreshResponse(page: Page) {
  return page.waitForResponse(response =>
    new URL(response.url()).pathname === refresh && response.request().method() === 'POST')
}

async function verifySession(page: Page, counters: { loginVisits: number }) {
  expect(await page.evaluate(() => Boolean(localStorage.getItem('GhaylStack.admin.accessToken')))).toBe(true)
  await expect(page).not.toHaveURL(/\/login(?:[/?#]|$)/)
  expect(counters.loginVisits).toBe(0)
}

test('selecting Arabic preserves the two profile names and refreshes the session', async ({ page }) => {
  const { writes, counters } = await openMenu(page)
  await select(page, arabic)
  await expect(language(page, 'اللغة')).toBeVisible()
  await expect.poll(() => writes[0]).toMatchObject({ ...names, locale: 'ar-OM' })
  await expect.poll(() => counters.refreshes).toBeGreaterThan(0)
})

test('choosing Arabic before the initial profile returns still saves the complete identity', async ({ page }) => {
  const initial = pauseResponse()
  const { counters, writes } = await openMenu(page, { readGate: initial.pending })
  await expect.poll(() => counters.reads).toBeGreaterThan(0)
  try {
    await select(page, arabic)
  } finally {
    initial.release()
  }
  await expect(language(page, 'اللغة')).toBeVisible()
  await expect.poll(() => writes[0]).toMatchObject({ ...names, locale: 'ar-OM' })
})

test('switching back during a pending refresh shares one request and keeps the session', async ({ page }) => {
  const renewal = pauseResponse()
  const { counters, writes } = await openMenu(page, { refreshGate: renewal.pending })
  const incoming = refreshResponse(page)
  try {
    await select(page, arabic)
    await expect(language(page, 'اللغة')).toBeVisible()
    await expect.poll(() => counters.refreshes).toBe(1)
    await select(page, english)
    await expect(language(page, 'Language')).toBeVisible()
    await expect.poll(() => writes.map(body => body.locale)).toEqual(['ar-OM', 'en-US'])
  } finally {
    renewal.release()
  }
  const response = await incoming
  expect(response.status()).toBe(200)
  await response.finished()
  await expect.poll(() => page.evaluate(() =>
    localStorage.getItem('GhaylStack.admin.refreshToken') === 'inert-renewal-1')).toBe(true)
  await verifySession(page, counters)
  expect(counters.refreshes).toBe(1)
})

test('a 401 during language renewal leaves the signed-in Arabic menu usable', async ({ page }) => {
  const { counters } = await openMenu(page, { refreshStatus: 401 })
  const incoming = refreshResponse(page)
  await select(page, arabic)
  const response = await incoming
  expect(response.status()).toBe(401)
  await response.finished()
  expect(counters.refreshes).toBeGreaterThan(0)
  await expect(language(page, 'اللغة')).toBeVisible()
  await verifySession(page, counters)
})

for (const phoneNumber of [null, '', '+1 202-555-0147']) {
  test('a locale change preserves phoneNumber ' + JSON.stringify(phoneNumber), async ({ page }) => {
    const { writes } = await openMenu(page, { phoneNumber })
    await select(page, arabic)
    await expect(language(page, 'اللغة')).toBeVisible()
    await expect.poll(() => writes[0]).toMatchObject({ locale: 'ar-OM', phoneNumber })
  })
}

test('a 500 saving Arabic keeps the local choice and shows the translated error', async ({ page }) => {
  const { writes } = await openMenu(page, { saveStatus: 500 })
  await select(page, arabic)
  await expect(page.getByText('لم يتم حفظ اللغة', { exact: true })).toBeVisible()
  await expect(language(page, 'اللغة')).toBeVisible()
  expect(writes[0].locale).toBe('ar-OM')
})
