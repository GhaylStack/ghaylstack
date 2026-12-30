import { expect, test } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const settings = '/settings/notifications'
const bell = { name: 'Open notifications bell', exact: true }

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await page.goto(settings)
})

test('notification preferences explain the pending email controls', async ({ page }) => {
  const panel = page.getByRole('region', { name: 'Notification preferences' })
  await expect(panel.getByRole('heading', { name: 'Notification preferences' })).toBeVisible()
  const status = panel.getByRole('status')
  await expect(status.getByRole('heading', {
    name: "Per-event preferences aren't tunable yet.",
    exact: true,
  })).toBeVisible()
  await expect(status.getByText(/granular per-event email opt-ins/i)).toBeVisible()
})

test('the preferences panel offers an accessible bell shortcut', async ({ page }) => {
  await expect(page.getByRole('main').getByRole('button', bell)).toBeVisible()
})

test('opening the bell leaves the notification settings URL unchanged', async ({ page }) => {
  await page.getByRole('main').getByRole('button', bell).click()
  const drawer = page.getByRole('dialog', { name: 'Notifications', exact: true })
  await expect(drawer).toBeVisible()
  await expect(page).toHaveURL(settings)
  await drawer.getByRole('button', { name: 'Close', exact: true }).click()
  await expect(drawer).toBeHidden()
  await expect(page.getByRole('heading', { name: 'Notification preferences' })).toBeVisible()
  await expect(page).toHaveURL(settings)
})
