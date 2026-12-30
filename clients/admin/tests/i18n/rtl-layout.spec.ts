import { expect, test, type Locator, type Page } from '@playwright/test'
import { fakeJwt, seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const arabic = {
  locale: 'ar-OM', direction: 'rtl', profile: 'فتح قائمة الملف الشخصي', language: 'اللغة',
  openNavigation: 'فتح قائمة التنقل', navigation: 'التنقل الرئيسي', option: 'العربية (عُمان)',
} as const
const english = {
  locale: 'en-US', direction: 'ltr', profile: 'Open profile menu', language: 'Language',
  openNavigation: 'Open navigation menu', navigation: 'Primary navigation', option: 'English (US)',
} as const

type Labels = typeof arabic | typeof english

async function home(page: Page, labels: Labels) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/tenants/**', paged([]))
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [])
  await mockJsonResponse(page, '**/api/v1/billing/invoices**', paged([]))
  let locale: string = labels.locale
  const saved: string[] = []
  await page.addInitScript(value => localStorage.setItem('GhaylStack.admin.lng', value), locale)
  await page.route('**/api/v1/identity/profile', route => {
    if (route.request().method() === 'PUT') {
      locale = route.request().postDataJSON().locale
      saved.push(locale)
    }
    return route.fulfill({
      json: { ...ADMIN_PROFILE, locale },
      headers: { ETag: '"layout-' + saved.length + '"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  const iat = Math.floor(Date.now() / 1000)
  await mockJsonResponse(page, '**/api/v1/identity/token/refresh', {
    token: fakeJwt({ ...TEST_USER, permissions: ADMIN_PERMS, iat, exp: iat + 3600 }),
    refreshToken: 'rtl-layout-test-renewal',
    refreshTokenExpiryTime: new Date(Date.now() + 86_400_000).toISOString(),
  }, { method: 'POST' })
  await page.goto('/?culture=' + labels.locale)
  await expect(page.getByRole('button', { name: labels.profile, exact: true })).toBeVisible()
  await verifyDocument(page, labels)
  return saved
}

async function verifyDocument(page: Page, labels: Labels) {
  await expect(page.locator('html')).toHaveAttribute('lang', labels.locale)
  await expect(page.locator('html')).toHaveAttribute('dir', labels.direction)
}

async function measure(locator: Locator) {
  await expect(locator).toBeVisible()
  const box = await locator.boundingBox()
  if (!box) throw new Error('No visible bounds for ' + locator)
  expect(box.width).toBeGreaterThan(0)
  expect(box.height).toBeGreaterThan(0)
  return box
}

for (const labels of [arabic, english]) {
  const rtl = labels.direction === 'rtl'
  test(labels.locale + ' desktop navigation and profile menu mirror their contents', async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 })
    await home(page, labels)
    // The named sidebar is the region docked against the viewport. Its links are inset.
    const sidebar = page.getByRole('complementary', { name: labels.navigation, exact: true })
    const nav = await measure(sidebar)
    const links = await measure(sidebar.getByRole('navigation', { name: labels.navigation, exact: true }))
    expect(links.x).toBeGreaterThanOrEqual(nav.x)
    expect(links.x + links.width).toBeLessThanOrEqual(nav.x + nav.width)
    if (rtl) expect(nav.x + nav.width).toBeGreaterThan(1400)
    else expect(nav.x).toBeLessThan(10)

    await page.getByRole('button', { name: labels.profile }).click()
    const menu = page.getByRole('menu', { name: labels.profile })
    await expect(menu).toHaveCSS('direction', labels.direction)
    await expect(menu.getByText(labels.language, { exact: true })).toBeVisible()
    await expect(menu.getByRole('menuitem', { name: /portugu[eê]s|portuguese|pt-BR/i })).toHaveCount(0)
    const choices = menu.getByRole('menuitem').filter({ has: page.locator('[lang]') })
    await expect(choices).toHaveText([arabic.option, english.option])
    for (const choice of [arabic, english]) {
      const item = menu.getByRole('menuitem', { name: choice.option, exact: true })
      const icon = await measure(item.locator('svg'))
      const text = await measure(item.getByText(choice.option, { exact: true }))
      if (rtl) expect(icon.x).toBeGreaterThan(text.x + text.width)
      else expect(icon.x + icon.width).toBeLessThan(text.x)
    }
  })

  test(labels.locale + ' mobile drawer rests on the leading edge and closes on Escape', async ({ page }) => {
    const width = 390
    await page.setViewportSize({ width, height: 844 })
    await home(page, labels)
    await page.getByRole('button', { name: labels.openNavigation }).click()
    const drawer = page.getByRole('dialog', { name: labels.navigation, exact: true })
    await expect(drawer).toBeVisible()
    await expect.poll(async () => {
      const box = await drawer.boundingBox()
      if (!box || box.width <= 0) return Infinity
      return Math.abs(rtl ? width - box.x - box.width : box.x)
    }).toBeLessThan(3)
    await page.keyboard.press('Escape')
    await expect(drawer).toBeHidden()
  })
}

test('the mounted dropdown tracks both changes of direction during a round trip', async ({ page }) => {
  const saved = await home(page, english)
  await page.getByRole('button', { name: english.profile }).click()
  const menu = page.getByRole('menu')
  await expect(menu).toHaveCSS('direction', english.direction)
  const portal = await menu.elementHandle()
  for (const labels of [arabic, english]) {
    await menu.getByRole('menuitem', { name: labels.option, exact: true }).click()
    await verifyDocument(page, labels)
    await expect(menu).toHaveCSS('direction', labels.direction)
    await expect(menu.getByText(labels.language, { exact: true })).toBeVisible()
    expect(await portal.evaluate(node => node.isConnected)).toBe(true)
    await expect.poll(() => saved.at(-1)).toBe(labels.locale)
  }
})
