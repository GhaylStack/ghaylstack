import { setTimeout as delay } from 'node:timers/promises'
import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const preference = 'GhaylStack.dashboard.lng'

async function mount(page: Page) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await page.addInitScript(key => localStorage.setItem(key, 'en-US'), preference)
  const languages: string[] = []
  const saves: unknown[] = []
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() === 'GET') languages.push(request.headers()['accept-language'])
    else if (request.method() === 'PUT') saves.push(request.postDataJSON())
    else return route.fallback()
    return route.fulfill({
      json: { ...DEFAULT_PROFILE, locale: 'en-US' },
      headers: { ETag: '"catalog"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  return { languages, saves }
}

// In a built client the common catalog has a content hash instead of a language
// code. English loads first as the fallback. A second distinct chunk is Arabic.
async function interceptArabic(page: Page, mode: 'fail' | 'delay') {
  let fallback: string | undefined
  const matches: string[] = []
  await page.route(url => {
    return /\/locales\/ar-OM\//i.test(url.pathname)
      || /\/assets\/(?:ar-OM|common)[.-].*\.js$/i.test(url.pathname)
  }, async route => {
    const asset = new URL(route.request().url()).pathname
    if (/\/assets\/common[.-]/.test(asset)) {
      fallback ??= asset
      if (fallback === asset) return route.continue()
    }
    matches.push(asset)
    if (mode === 'fail') return route.abort()
    await delay(750)
    return route.continue()
  })
  return matches
}

test('boot without the Arabic resource uses English even on the first request', async ({ page }) => {
  const { languages } = await mount(page)
  const matches = await interceptArabic(page, 'fail')
  await page.goto('/?culture=ar-OM')
  await expect(page.getByRole('button', { name: 'Open profile menu', exact: true })).toBeVisible()
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
  await expect.poll(() => languages[0]).toBe('en-US')
  expect(matches.length).toBeGreaterThan(0)
})

test('slow Arabic startup never paints an English login heading', async ({ page }) => {
  await installShellMocks(page)
  const matches = await interceptArabic(page, 'delay')
  await page.addInitScript(() => {
    const flashed = /ghaylstack\s+Administration/i
    const observer = new MutationObserver(changes => {
      const root = document.getElementById('root')
      if (!root) return
      const current = root.textContent ?? ''
      if (current.includes('إدارة GhaylStack')) document.documentElement.dataset.sawArabic = 'yes'
      if (flashed.test(current)) document.documentElement.dataset.englishFlash = 'yes'
      for (const change of changes) {
        if (!root.contains(change.target)) continue
        const additions = Array.from(change.addedNodes, node => node.textContent).join('')
        if (flashed.test(additions) || flashed.test(change.oldValue ?? '')) {
          document.documentElement.dataset.englishFlash = 'yes'
        }
      }
    })
    observer.observe(document, { subtree: true, childList: true, characterData: true, characterDataOldValue: true })
  })
  await page.goto('/login?culture=ar-OM')
  await expect(page.locator('#root').getByText('إدارة GhaylStack', { exact: true })).toBeVisible()
  expect(matches.length).toBeGreaterThan(0)
  await expect(page.locator('html')).toHaveAttribute('data-saw-arabic', 'yes')
  await expect(page.locator('html')).not.toHaveAttribute('data-english-flash', 'yes')
})

test('a failed switch preserves the stored choice and does not save a profile', async ({ page }) => {
  const { saves } = await mount(page)
  const matches = await interceptArabic(page, 'fail')
  await page.goto('/')
  await page.getByRole('button', { name: 'Open profile menu', exact: true }).click()
  await page.getByRole('menuitem', { name: /^العربية/ }).click()
  await expect(page.getByText('Language not changed', { exact: true })).toBeVisible()
  expect(matches.length).toBeGreaterThan(0)
  await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
  expect(await page.evaluate(key => localStorage.getItem(key), preference)).toBe('en-US')
  expect(saves).toHaveLength(0)
})
