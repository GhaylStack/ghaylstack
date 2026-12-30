import { expect, test } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

test('the dashboard renders the complete accented name from the session', async ({ page }) => {
  await installShellMocks(page)
  // Keep the profile mock unchanged so only the session supplies this display name.
  await seedAuthedSession(page, { ...TEST_USER, firstName: 'Inés', lastName: 'Müller' })

  await page.goto('/')
  await expect(page.getByText('Inés Müller', { exact: true })).toBeVisible()
  await expect(page.getByText('Ã')).toHaveCount(0)
})
