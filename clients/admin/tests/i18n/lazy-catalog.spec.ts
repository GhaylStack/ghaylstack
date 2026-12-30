import { expect, test, type Page } from '@playwright/test'
import { fakeJwt, seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const profileButton = (page: Page) => page.getByRole('button', { name: 'Open profile menu', exact: true })
const preference = 'GhaylStack.admin.lng'

async function account(page: Page) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/tenants/**', paged([]))
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [])
  await mockJsonResponse(page, '**/api/v1/billing/invoices**', paged([]))
  await page.addInitScript(key => localStorage.setItem(key, 'en-US'), preference)
  const reads: (string | undefined)[] = []
  let writes = 0
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() === 'GET') reads.push(request.headers()['accept-language'])
    else if (request.method() === 'PUT') writes++
    else return route.abort()
    return route.fulfill({
      json: { ...ADMIN_PROFILE, locale: 'en-US' },
      headers: { ETag: '"catalog-reader"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  const iat = Math.floor(Date.now() / 1000)
  await mockJsonResponse(page, '**/api/v1/identity/token/refresh', {
    token: fakeJwt({ ...TEST_USER, permissions: ADMIN_PERMS, iat, exp: iat + 3600 }),
    refreshToken: 'lazy-catalog-test-renewal',
    refreshTokenExpiryTime: new Date(Date.now() + 86_400_000).toISOString(),
  }, { method: 'POST' })
  return { reads, writes: () => writes }
}

async function arabicCatalog(page: Page, mode: 'failed' | 'delayed') {
  let hits = 0
  // Vite serves the source locale module and the built app serves a hashed JS chunk.
  const catalog = /\/(?:src\/.+\/ar-OM(?:[./-]|$)|assets\/ar-OM-[^/]+\.js$)/i
  await page.route(url => catalog.test(url.pathname), async route => {
    hits++
    if (mode === 'failed') return route.abort('failed')
    await new Promise(resolve => setTimeout(resolve, 750))
    return route.fallback()
  })
  return () => hits
}

test('a broken startup catalog falls back before the first profile request', async ({ page }) => {
  const { reads } = await account(page)
  const hits = await arabicCatalog(page, 'failed')
  await page.goto('/?culture=ar-OM')
  await expect(profileButton(page)).toBeVisible()
  expect(hits()).toBeGreaterThan(0)
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
  await expect.poll(() => reads[0]).toBe('en-US')
})

type TraceWindow = typeof window & { adminStartup: { english: boolean, arabic: boolean } }

test('a slow Arabic login never renders the English identifier', async ({ page }) => {
  const hits = await arabicCatalog(page, 'delayed')
  await page.addInitScript(() => {
    const seen = { english: false, arabic: false }
    Object.assign(window, { adminStartup: seen })
    function record(value: string | null) {
      if (value?.includes('Platform Admin')) seen.english = true
      if (value?.includes('إدارة المنصة')) seen.arabic = true
    }

    // Observe the root from its creation. Include removed text from changes in a single frame.
    new MutationObserver(records => {
      const root = document.getElementById('root')
      if (!root) return
      record(root.textContent)
      for (const mutation of records) {
        if (!root.contains(mutation.target)) continue
        record(mutation.oldValue)
        mutation.removedNodes.forEach(node => record(node.textContent))
      }
    }).observe(document, { subtree: true, childList: true, characterData: true, characterDataOldValue: true })
  })
  await page.goto('/login?culture=ar-OM')
  await expect(page.locator('#root').getByText('إدارة المنصة', { exact: true })).toBeVisible()
  expect(hits()).toBeGreaterThan(0)
  const observed = await page.evaluate(() => (window as TraceWindow).adminStartup)
  expect(observed).toEqual({ english: false, arabic: true })
})

test('an unavailable Arabic switch preserves English and sends no save', async ({ page }) => {
  const { writes } = await account(page)
  const hits = await arabicCatalog(page, 'failed')
  await page.goto('/')
  await profileButton(page).click()
  const menu = page.getByRole('menu')
  await expect(menu.getByText('Language', { exact: true })).toBeVisible()
  await menu.getByRole('menuitem', { name: 'العربية (عُمان)' }).click()
  await expect(page.getByText('Language not changed', { exact: true })).toBeVisible()
  expect(hits()).toBeGreaterThan(0)
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
  expect(await page.evaluate(key => localStorage.getItem(key), preference)).toBe('en-US')
  expect(writes()).toBe(0)
})
