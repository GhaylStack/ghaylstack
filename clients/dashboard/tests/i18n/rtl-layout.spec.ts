import { readFileSync } from 'node:fs'
import { expect, test, type Page, type Locator } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

function labels(locale: string): Record<string, string> {
  return JSON.parse(readFileSync('src/locales/' + locale + '/common.json', 'utf8'))
}

const locales = [
  { locale: 'ar-OM', dir: 'rtl', text: labels('ar-OM') },
  { locale: 'en-US', dir: 'ltr', text: labels('en-US') },
] as const
type Display = (typeof locales)[number]

async function start(page: Page, { locale, dir }: Display) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await page.addInitScript(lang => localStorage.setItem('GhaylStack.dashboard.lng', lang), locale)
  const saves: string[] = []
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() === 'PUT') saves.push(request.postDataJSON().locale)
    else if (request.method() !== 'GET') return route.fallback()
    return route.fulfill({
      json: { ...DEFAULT_PROFILE, locale: saves.at(-1) ?? locale },
      headers: { ETag: '"layout-' + saves.length + '"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  await page.goto('/')
  await expect(page.locator('html')).toHaveAttribute('lang', locale)
  await expect(page.locator('html')).toHaveAttribute('dir', dir)
  return saves
}

async function box(locator: Locator) {
  await expect(locator).toBeVisible()
  const bounds = await locator.boundingBox()
  if (!bounds) throw new Error('Missing bounding box for ' + locator)
  return bounds
}

for (const display of locales) {
  const { locale, dir, text } = display
  test(locale + ' mirrors desktop navigation and profile menu', async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 })
    await start(page, display)
    const nav = await box(page.getByRole('complementary', { name: text['nav.primary'], exact: true }))
    await expect(page.getByRole('navigation')).toBeVisible()
    if (dir === 'rtl') expect(nav.x + nav.width).toBeGreaterThan(1400)
    else expect(nav.x).toBeLessThan(10)
    await page.getByRole('button', { name: text['profileMenu.open'], exact: true }).click()
    const menu = page.getByRole('menu')
    await expect(menu).toHaveCSS('direction', dir)
    await expect(menu.getByText(text.language, { exact: true })).toBeVisible()
    const arabic = menu.getByRole('menuitem').nth(0)
    await expect(arabic).toHaveText(text['language.arOM'])
    await expect(menu.getByRole('menuitem').nth(1)).toHaveText(text['language.enUS'])
    await expect(menu.getByRole('menuitem', { name: text['language.ptBR'], exact: true })).toHaveCount(0)
    const icon = await box(arabic.locator('svg').first())
    const label = await box(arabic.getByText(text['language.arOM'], { exact: true }))
    if (dir === 'rtl') expect(icon.x).toBeGreaterThan(label.x + label.width)
    else expect(icon.x + icon.width).toBeLessThan(label.x)
  })

  test(locale + ' docks the mobile drawer at the reading edge', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await start(page, display)
    await page.getByRole('button', { name: text['nav.openMenu'], exact: true }).click()
    const drawer = page.getByRole('dialog', { name: text['nav.primary'], exact: true })
    await expect(drawer).toBeVisible()
    await expect.poll(async () => {
      const rect = await box(drawer)
      return Math.abs(dir === 'rtl' ? 390 - rect.x - rect.width : rect.x)
    }).toBeLessThan(3)
    await page.keyboard.press('Escape')
    await expect(drawer).toBeHidden()
  })
}

test('the mounted menu tracks both language changes and their saves', async ({ page }) => {
  const [arabic, english] = locales
  const saves = await start(page, english)
  await page.getByRole('button', { name: english.text['profileMenu.open'], exact: true }).click()
  const menu = page.getByRole('menu')
  const portal = await menu.elementHandle()
  for (const display of [arabic, english]) {
    const { dir, locale } = display
    const name = display.text[dir === 'rtl' ? 'language.arOM' : 'language.enUS']
    await menu.getByRole('menuitem', { name, exact: true }).click()
    await expect(page.locator('html')).toHaveAttribute('lang', locale)
    await expect(page.locator('html')).toHaveAttribute('dir', dir)
    await expect(menu).toHaveCSS('direction', dir)
    expect(await menu.evaluate((node, initial) => node === initial, portal)).toBe(true)
    await expect.poll(() => saves.at(-1)).toBe(locale)
  }
  expect(saves).toEqual(['ar-OM', 'en-US'])
})
