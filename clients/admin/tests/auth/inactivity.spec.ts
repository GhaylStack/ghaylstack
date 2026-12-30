import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const idle = 2000
const warning = 3000

async function waitForWarning(page: Page) {
  const now = Date.now()
  await page.clock.install({ time: now })
  // Freeze the clock before mounting so page load never consumes the idle budget.
  await page.clock.pauseAt(now + 10000)
  await mockJsonResponse(page, '**/config.json', {
    apiBase: '',
    defaultTenant: 'root',
    defaultLanguage: 'en-US',
    inactivityIdleMs: idle,
    inactivityWarningMs: warning,
  })
  await installAdminShellMocks(page, [])
  await seedAuthedSession(page, TEST_USER)
  await page.goto('/settings/security')
  await expect(page.getByRole('main')).toBeVisible()
  await expect(page).toHaveURL('/settings/security')
  const dialog = page.getByRole('dialog')
  await page.clock.runFor(idle - 1)
  await expect(dialog).toHaveCount(0)
  await page.clock.runFor(2)
  await expect(dialog).toBeVisible()
  const stay = dialog.getByRole('button', { name: "I'm here", exact: true })
  await expect(stay).toBeVisible()
  return { dialog, stay }
}

test('the idle threshold opens the presence dialog', async ({ page }) => {
  const { dialog } = await waitForWarning(page)
  await expect(dialog).toHaveAccessibleName('Still there?')
  await expect(dialog.getByRole('heading', { name: 'Still there?', exact: true })).toBeVisible()
})

test('staying dismisses the warning and keeps the security page open', async ({ page }) => {
  const { dialog, stay } = await waitForWarning(page)
  await stay.click()
  await expect(dialog).toBeHidden()
  // Cross the original deadline to catch a countdown that was hidden but not cancelled.
  await page.clock.runFor(warning)
  await expect(page).not.toHaveURL(/\/login/)
  await expect(page).toHaveURL('/settings/security')
})

test('an unanswered countdown signs out with an inactivity explanation', async ({ page }) => {
  const { dialog } = await waitForWarning(page)
  await page.clock.runFor(warning - 2)
  await expect(dialog).toBeVisible()
  await expect(page).toHaveURL('/settings/security')
  await page.clock.runFor(2)
  await expect(page).toHaveURL(/\/login(?:\?|$)/)
  await expect(page.getByText(/signed out.*inactivity/i)).toBeVisible()
})
