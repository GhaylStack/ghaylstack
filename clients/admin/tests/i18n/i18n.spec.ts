import { expect, test, type Page } from '@playwright/test'
import { fakeJwt, seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const openProfile = (page: Page) => page.getByRole('button', { name: 'Open profile menu', exact: true })

async function boot(page: Page, stored?: string) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/tenants/**', paged([]))
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [])
  await mockJsonResponse(page, '**/api/v1/billing/invoices**', paged([]))
  if (stored) {
    await page.addInitScript(value => localStorage.setItem('GhaylStack.admin.lng', value), stored)
  }
  const languages: (string | undefined)[] = []
  let locale = stored ?? null
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() === 'GET') languages.push(request.headers()['accept-language'])
    else if (request.method() === 'PUT') locale = request.postDataJSON().locale
    else return route.abort()
    return route.fulfill({
      json: { ...ADMIN_PROFILE, locale },
      headers: { ETag: '"startup"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  const iat = Math.floor(Date.now() / 1000)
  await mockJsonResponse(page, '**/api/v1/identity/token/refresh', {
    token: fakeJwt({ ...TEST_USER, permissions: ADMIN_PERMS, iat, exp: iat + 3600 }),
    refreshToken: 'i18n-test-renewal',
    refreshTokenExpiryTime: new Date(Date.now() + 86_400_000).toISOString(),
  }, { method: 'POST' })
  return languages
}

test('default startup exposes a named English profile control', async ({ page }) => {
  await boot(page)
  await page.goto('/')
  await expect(openProfile(page)).toBeVisible()
})

test('the very first profile read uses the English preference', async ({ page }) => {
  const languages = await boot(page, 'en-US')
  await page.goto('/')
  await expect.poll(() => languages[0]).toBe('en-US')
})

test('the Arabic culture query is applied before reading the profile', async ({ page }) => {
  const languages = await boot(page)
  await page.goto('/?culture=ar-OM')
  await expect.poll(() => languages[0]).toBe('ar-OM')
})

test('document language follows the culture on successive visits', async ({ page }) => {
  await boot(page)
  for (const culture of ['ar-OM', 'en-US']) {
    await page.goto('/?culture=' + culture)
    await expect(page.getByRole('button', {
      name: culture === 'ar-OM' ? 'فتح قائمة الملف الشخصي' : 'Open profile menu',
      exact: true,
    })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', culture)
  }
})

test('a Portuguese query, preference and profile all resolve to English', async ({ page }) => {
  const languages = await boot(page, 'pt-BR')
  await page.goto('/?culture=pt-BR')
  await expect.poll(() => languages[0]).toBe('en-US')
  await openProfile(page).click()
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
  const menu = page.getByRole('menu')
  await expect(menu.getByText('Language', { exact: true })).toBeVisible()
  await expect(menu.getByRole('menuitem', { name: /portugu[eê]s|portuguese|pt-BR/i })).toHaveCount(0)
  await expect(menu.locator('[lang^="pt"]')).toHaveCount(0)
})
