import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

async function start(page: Page) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await page.addInitScript(() => localStorage.setItem('GhaylStack.dashboard.lng', 'en-US'))
  let locale = 'en-US'
  await page.route('**/api/v1/identity/profile', route => {
    const request = route.request()
    if (request.method() !== 'GET' && request.method() !== 'PUT') return route.fallback()
    if (request.method() === 'PUT') locale = request.postDataJSON().locale
    return route.fulfill({
      json: { ...DEFAULT_PROFILE, locale },
      headers: { ETag: '"shell"', 'Access-Control-Expose-Headers': 'ETag' },
    })
  })
  await page.goto('/')
  await expect(page.getByRole('link', { name: 'Overview', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Open profile menu', exact: true }).click()
}

test('English navigation exposes overview and the profile menu groups', async ({ page }) => {
  await start(page)
  await expect(page.getByRole('menu').getByText('Theme', { exact: true })).toBeVisible()
  await expect(page.getByRole('menu').getByText('Account', { exact: true })).toBeVisible()
})

test('the navigation and open menu adopt Arabic together', async ({ page }) => {
  await start(page)
  await page.getByRole('menuitem', { name: /^العربية/ }).click()
  await expect(page.getByRole('menu').getByText('اللغة', { exact: true })).toBeVisible()
  await expect(page.getByRole('menu').getByText('السمة', { exact: true })).toBeVisible()
  await expect(page.getByRole('menu').getByText('الحساب', { exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'نظرة عامة', exact: true })).toBeVisible()
})
