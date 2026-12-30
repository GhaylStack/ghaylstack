import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const englishMenu = 'Open profile menu'
const arabicMenu = 'فتح قائمة الملف الشخصي'

async function session(page: Page, locale: string) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  const reads: string[] = []
  const writes: unknown[] = []
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() === 'GET') reads.push(request.headers()['accept-language'])
    else if (request.method() === 'PUT') writes.push(request.postDataJSON())
    else return route.fallback()
    return route.fulfill({
      json: { ...DEFAULT_PROFILE, locale },
      headers: { ETag: '"startup"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  return { reads, writes }
}

test.describe('a retired language at every preference source', () => {
  test.use({ locale: 'pt-BR' })

  for (const variant of [
    { defaultLanguage: 'ar', lang: 'ar-OM', dir: 'rtl', name: arabicMenu },
    { defaultLanguage: 'pt-BR', lang: 'en-US', dir: 'ltr', name: englishMenu },
  ]) {
    const { defaultLanguage, lang, dir, name } = variant
    test('deployment default ' + defaultLanguage + ' resolves to ' + lang, async ({ page }) => {
      const { reads, writes } = await session(page, 'pt-BR')
      await page.addInitScript(() => localStorage.setItem('GhaylStack.dashboard.lng', 'pt-BR'))
      let configurations = 0
      await page.route('**/config.json', async route => {
        const response = await route.fetch()
        const config = await response.json()
        configurations++
        return route.fulfill({
          response,
          json: { ...config, defaultLanguage, showPortugueseLanguage: true },
        })
      })
      const retired: string[] = []
      const bundledCommon = new Set<string>()
      page.on('request', request => {
        const { pathname } = new URL(request.url())
        if (/\/(?:src\/locales|assets)\/.*pt[-_.]?BR/i.test(pathname)) retired.push(pathname)
        if (/\/assets\/common-.*\.js$/.test(pathname)) bundledCommon.add(pathname)
      })

      await page.goto('/?culture=pt-BR')
      await expect.poll(() => reads[0]).toBe(lang)
      await expect(page.locator('html')).toHaveAttribute('lang', lang)
      await expect(page.locator('html')).toHaveAttribute('dir', dir)
      await page.getByRole('button', { name, exact: true }).click()
      const menu = page.getByRole('menu')
      await expect(menu.getByRole('menuitem', { name: 'العربية (عُمان)', exact: true })).toBeVisible()
      await expect(menu.getByRole('menuitem', { name: 'English (US)', exact: true })).toBeVisible()
      await expect(menu.getByRole('menuitem', { name: /portugu|البرتغالية/i })).toHaveCount(0)
      expect(await page.evaluate(() => navigator.language)).toBe('pt-BR')
      expect(configurations).toBeGreaterThan(0)
      expect(writes).toHaveLength(0)
      expect(retired).toEqual([])
      // A bundle can omit the locale from its filenames. Only English and the
      // selected language may contribute a common catalog.
      expect(bundledCommon.size).toBeLessThanOrEqual(lang === 'en-US' ? 1 : 2)
    })
  }
})

test('the root exposes the accessible English menu button', async ({ page }) => {
  await session(page, 'en-US')
  await page.goto('/')
  await expect(page.getByRole('button', { name: englishMenu, exact: true })).toBeVisible()
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
})

test('the first profile read carries the stored English preference', async ({ page }) => {
  const { reads } = await session(page, 'en-US')
  await page.addInitScript(() => localStorage.setItem('GhaylStack.dashboard.lng', 'en-US'))
  await page.goto('/')
  await expect.poll(() => reads[0]).toBe('en-US')
})

test('an explicit Arabic culture applies before the first profile read', async ({ page }) => {
  const { reads } = await session(page, 'ar-OM')
  await page.goto('/?culture=ar-OM')
  await expect.poll(() => reads[0]).toBe('ar-OM')
})
