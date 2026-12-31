import { expect, test } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

test('the warning rounds up partial seconds and allows explicit sign-out without an expiry notice', async ({ page }) => {
  const now = Date.now()
  await page.clock.install({ time: new Date(now - 60_000) })
  await page.clock.pauseAt(new Date(now))
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await mockJsonResponse(page, '**/config.json', {
    apiBase: '', defaultTenant: TEST_USER.tenant, defaultLanguage: 'en-US',
    inactivityIdleMs: 2_000, inactivityWarningMs: 2_500,
  })
  await page.goto('/settings/security')
  await expect(page.getByRole('main')).toBeVisible()
  await page.clock.runFor(2_001)

  const warning = page.getByRole('dialog', { name: 'Still there?' })
  const remaining = warning.getByRole('progressbar', { name: 'seconds' })
  await expect(remaining).toHaveAttribute('max', '3')
  await expect(warning.getByRole('timer')).toHaveText('3 seconds')
  await page.keyboard.press('Escape')
  await page.clock.runFor(1_000)
  await expect(remaining).toHaveAttribute('value', '2')
  await warning.getByRole('button', { name: 'Sign out now' }).click()
  await expect(page).toHaveURL(/\/login(?:\?|$)/)
  await page.clock.resume()
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
  await expect(page.getByText('You were signed out due to inactivity.')).toHaveCount(0)
})
