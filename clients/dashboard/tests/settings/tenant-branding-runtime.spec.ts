import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import {
  IMPERSONATED_USER,
  OPERATOR_ACTOR,
  seedAuthedSession,
  seedImpersonationSession,
  TEST_USER,
} from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'
import { THEME } from '../helpers/tenant-theme'

const view = 'Permissions.Tenants.ViewTheme'
const update = 'Permissions.Tenants.UpdateTheme'
const themeURL = '**/api/v1/tenants/theme'
const tenantStyles = 'style[data-tenant-palette]'

test.use({ colorScheme: 'light', serviceWorkers: 'block' })

test.beforeEach(async ({ context, baseURL }) => {
  const origin = new URL('/', baseURL).origin
  await context.route(url => url.origin !== origin, route => route.abort())
})

function primary(page: Page) {
  return page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--primary').trim())
}

function branded(primary: string, icon?: string) {
  return {
    ...THEME,
    isDefault: false,
    lightPalette: { ...THEME.lightPalette, primary },
    brandAssets: { ...THEME.brandAssets, logoUrl: icon ?? null, faviconUrl: icon ?? null },
  }
}

async function expectLogo(page: Page, url: string) {
  const logo = page.getByRole('complementary').getByRole('img', { name: 'GhaylStack' })
  await expect(logo).toBeVisible()
  await expect(logo).toHaveAttribute('src', url)
  await expect.poll(() => logo.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0)
}

test.describe('Arabic dashboard', () => {
  test.use({ locale: 'ar-OM' })

  test('switching tenants replaces the brand until impersonation ends', async ({ page, context, baseURL }) => {
    const first = new URL('/icon-192.png', baseURL).href
    const second = new URL('/icon-512.png', baseURL).href
    await seedAuthedSession(page, TEST_USER)
    await installShellMocks(page, [view])
    await mockJsonResponse(page, themeURL, branded('#336655', first), { method: 'GET' })
    await page.goto('/')
    await expect.poll(() => primary(page)).toBe('#336655')
    await expectLogo(page, first)
    await expect(page.getByRole('banner')).toContainText(TEST_USER.tenant)
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    await expect(page.locator('body')).toHaveCSS('font-family', /Tajawal/)
    await page.close()

    // Use the same browser storage with a single initializer for the new identity.
    const next = await context.newPage()
    await seedImpersonationSession(next, { ...IMPERSONATED_USER, tenant: 'globex' }, OPERATOR_ACTOR)
    await installShellMocks(next, [view])
    await mockJsonResponse(next, themeURL, branded('#873554', second), { method: 'GET' })
    const end = '**/api/v1/identity/impersonation/end'
    await mockJsonResponse(next, end, null, { method: 'POST' })
    await next.goto('/')
    await expect.poll(() => primary(next)).toBe('#873554')
    await expectLogo(next, second)
    await expect(next.getByRole('banner')).toContainText('globex')
    await expect(next.locator('link[rel="icon"]')).toHaveAttribute('href', second)
    const leaving = next.waitForRequest(end)
    await next.getByRole('button', { name: 'إنهاء انتحال الهوية', exact: true }).click()
    expect((await leaving).method()).toBe('POST')
    await expect(next).toHaveURL(/\/login(?:[?#]|$)/)
    await expect(next.locator(tenantStyles)).toHaveCount(0)
    await expect(next.locator('img[src$="/icon-512.png"]')).toHaveCount(0)
    await expect(next.locator('link[rel="icon"]')).toHaveCount(4)
    await expect(next.locator('link[data-tenant-icon]')).toHaveCount(0)
  })
})

test('an account without theme grants neither fetches nor edits branding', async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  const seen: string[] = []
  page.on('request', request => {
    if (new URL(request.url()).pathname.startsWith('/api/v1/tenants/theme')) seen.push(request.method())
  })
  const permissions = page.waitForResponse('**/api/v1/identity/permissions')
  await page.goto('/settings/branding')
  await permissions
  const main = page.getByRole('main')
  await expect(main).toBeVisible()
  await expect(main.getByRole('heading', { name: 'You do not have access to this page.' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Save branding' })).toHaveCount(0)
  expect(seen).toEqual([])
})

test('a logo alone leaves the violet accent in place and loads only local resources', async ({ page, baseURL }) => {
  const origin = new URL('/', baseURL).origin
  const logoUrl = new URL('/icon-192.png', origin).href
  // The overview also probes readiness. Keep that request in this browser test and
  // verify that a temporarily unavailable backend does not hide the tenant brand.
  const probes: string[] = []
  await page.route(new URL('/health/ready', origin).href, async route => {
    const request = route.request()
    probes.push(request.method())
    expect(await request.headerValue('authorization')).toBeNull()
    expect(await request.headerValue('cookie')).toBeNull()
    await route.fulfill({ status: 503, json: { status: 'Unhealthy', results: [] } })
  })
  // Exercise the same-origin deployment profile even when Vite points to a separate API.
  await page.route(new URL('/config.json', origin).href, async route => {
    const response = await route.fetch({ maxRedirects: 0 })
    expect(response.status()).toBe(200)
    const settings = await response.json()
    await route.fulfill({ response, json: { ...settings, apiBase: '' } })
  })
  const foreign: string[] = []
  page.on('request', request => {
    const destination = new URL(request.url()).origin
    if (destination !== origin) foreign.push(destination)
  })
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, [view])
  await page.addInitScript(() => localStorage.setItem('GhaylStack.accent', 'violet'))
  await mockJsonResponse(page, themeURL, {
    ...THEME,
    isDefault: false,
    brandAssets: { ...THEME.brandAssets, logoUrl },
  }, { method: 'GET' })
  await page.goto('/')
  await expect.poll(() => probes.length).toBeGreaterThan(0)
  await expectLogo(page, logoUrl)
  await expect(page.locator(tenantStyles)).toHaveCount(0)
  await expect(page.locator('html')).toContainClass('accent-violet')
  expect([...new Set(probes)]).toEqual(['GET'])
  expect(foreign).toEqual([])
})

test('personal colour survives tenant edits, reset and ordinary sign-out', async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, [view, update])
  let current: typeof THEME | ReturnType<typeof branded> = THEME
  await page.route(themeURL, route => {
    const request = route.request()
    if (request.method() === 'PUT') {
      current = branded(request.postDataJSON().lightPalette.primary)
    } else if (request.method() !== 'GET') {
      return route.fallback()
    }
    return route.fulfill({ json: current })
  })
  await page.route(themeURL + '/reset', route => {
    if (route.request().method() !== 'POST') return route.fallback()
    current = THEME
    return route.fulfill({ json: current })
  })
  await page.goto('/settings/appearance')
  const custom = page.getByRole('button', { name: 'Custom accent' })
  await custom.click()
  await page.getByRole('slider', { name: 'Hue' }).press('ArrowRight')
  await page.getByRole('button', { name: 'Apply accent' }).click()
  await expect(custom).toHaveAttribute('aria-pressed', 'true')
  const accent = () => page.evaluate(() => localStorage.getItem('GhaylStack.accent'))
  await expect.poll(accent).toBe('custom')
  const personal = await primary(page)
  expect(personal).not.toBe('')
  await page.getByRole('link', { name: 'Branding', exact: true }).click()
  const input = page.getByRole('region', { name: 'Light palette' })
    .getByRole('textbox', { name: 'Primary color', exact: true })
  const save = page.getByRole('button', { name: 'Save branding' })
  await input.fill('#774488')
  await expect(page.getByText(/unsaved/i)).toBeVisible()
  await expect.poll(accent).toBe('custom')
  await expect.poll(() => primary(page)).toBe(personal)
  await save.click()
  await expect.poll(() => primary(page)).toBe('#774488')
  await page.getByRole('button', { name: 'Reset branding to defaults' }).click()
  await expect.poll(() => primary(page)).toBe(personal)
  await expect.poll(accent).toBe('custom')

  await input.fill('#115599')
  await save.click()
  await expect.poll(() => primary(page)).toBe('#115599')
  await page.getByRole('button', { name: 'Open profile menu' }).click()
  await page.getByRole('menuitem', { name: 'Sign out' }).click()
  const confirmation = page.getByRole('dialog', { name: /sign out/i })
  await confirmation.getByRole('button', { name: 'Sign out', exact: true }).click()
  await expect(page).toHaveURL(/\/login(?:[?#]|$)/)
  await expect(page.locator(tenantStyles)).toHaveCount(0)
  await expect.poll(() => primary(page)).toBe(personal)
})
