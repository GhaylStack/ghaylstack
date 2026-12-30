import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const idle = 2_000
const warning = 3_000

function stay(page: Page) {
  return page.getByRole('dialog').getByRole('button', { name: "I'm here", exact: true })
}

test.beforeEach(async ({ page }) => {
  // Freeze time before the dashboard starts timers, even on a slow first load.
  const now = Date.now()
  await page.clock.install({ time: new Date(now - 60_000) })
  await page.clock.pauseAt(new Date(now))
  await installShellMocks(page)
  await seedAuthedSession(page, TEST_USER)
  await mockJsonResponse(page, '**/config.json', {
    apiBase: '',
    defaultTenant: 'root',
    defaultLanguage: 'en-US',
    demoMode: false,
    inactivityIdleMs: idle,
    inactivityWarningMs: warning,
  })
  await page.goto('/settings/security')
  await expect(page.getByRole('main')).toBeVisible()
  await expect(page).toHaveURL('/settings/security')
  await page.clock.runFor(idle - 1)
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await page.clock.runFor(2)
  await expect(stay(page)).toBeVisible()
})

test('the idle limit opens a presence check dialog', async ({ page }) => {
  const prompt = page.getByRole('dialog', { name: 'Still there?', exact: true })
  await expect(prompt).toBeVisible()
  await expect(prompt.getByRole('heading', { name: 'Still there?', exact: true })).toBeVisible()
})

test('affirming presence dismisses the dialog and leaves the session open', async ({ page }) => {
  await stay(page).click()
  await expect(page.getByRole('dialog')).toBeHidden()
  await expect(page).not.toHaveURL(/\/login/)
  await expect(page.getByRole('main')).toBeVisible()
})

test('an unanswered countdown signs out with an inactivity notice', async ({ page }) => {
  await page.clock.runFor(warning)
  await expect(page).toHaveURL(/\/login(?:\?|$)/)
  await page.clock.resume()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  const notice = page.getByRole('main').getByRole('status')
  await expect(notice).toBeVisible()
  await expect(notice).toHaveText('You were signed out due to inactivity.')
})
