import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const preference = 'GhaylStack.dashboard.lng'

async function fixedProfile(page: Page, locale: string) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  const events: string[] = []
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() === 'PUT') events.push('save ' + request.postDataJSON().locale)
    else if (request.method() === 'GET') events.push('read ' + locale)
    else return route.fallback()
    return route.fulfill({
      json: { ...DEFAULT_PROFILE, locale },
      headers: { ETag: '"unchanged"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  return events
}

test('the active selection survives a stale profile reread', async ({ page }) => {
  const events = await fixedProfile(page, 'en-US')
  await page.addInitScript(key => localStorage.setItem(key, 'en-US'), preference)
  await page.goto('/')
  const html = page.locator('html')
  await expect(html).toHaveAttribute('lang', 'en-US')
  await page.getByRole('button', { name: 'Open profile menu', exact: true }).click()
  const reread = page.waitForResponse(response =>
    events.includes('save ar-OM') && response.request().method() === 'GET'
    && response.url().endsWith('/api/v1/identity/profile'),
  )
  await page.getByRole('menuitem', { name: /^العربية/ }).click()
  await (await reread).finished()
  await expect(page.getByRole('menu').getByText('اللغة', { exact: true })).toBeVisible()
  await expect(html).toHaveAttribute('lang', 'ar-OM')
  expect(await page.evaluate(key => localStorage.getItem(key), preference)).toBe('ar-OM')
  expect(events.at(-1)).toBe('read en-US')
})

test('a fresh session adopts Arabic from its profile', async ({ page }) => {
  const events = await fixedProfile(page, 'ar-OM')
  await page.addInitScript(key => localStorage.removeItem(key), preference)
  await page.goto('/')
  await expect(page.getByRole('button', { name: 'فتح قائمة الملف الشخصي', exact: true })).toBeVisible()
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  expect(events[0]).toBe('read ar-OM')
})
