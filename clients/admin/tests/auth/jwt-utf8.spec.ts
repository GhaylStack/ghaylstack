import { expect, test } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

test('the shell decodes a UTF-8 first name without mojibake', async ({ page }) => {
  const firstName = 'Élodie'
  // Keep the profile response unaccented so only the access payload can supply this name.
  await installAdminShellMocks(page, [])
  await seedAuthedSession(page, { ...TEST_USER, firstName })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: `Overview, ${firstName}`, exact: true })).toBeVisible()
  await expect(page.getByText(/Ã/)).toHaveCount(0)
})
