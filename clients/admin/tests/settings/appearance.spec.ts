import { expect, test } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks } from '../helpers/shell-mocks'

const preference = 'GhaylStack.admin.theme'

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
})

test('the theme picker presents both color choices', async ({ page }) => {
  await page.goto('/settings/appearance')
  await expect(page.getByRole('heading', { name: 'Theme', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Light', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Dark', exact: true })).toBeVisible()
})

test('the selected theme and document class change together', async ({ page }) => {
  await page.addInitScript(key => localStorage.setItem(key, 'light'), preference)
  await page.goto('/settings/appearance')
  const dark = page.getByRole('button', { name: 'Dark', exact: true })
  const light = page.getByRole('button', { name: 'Light', exact: true })
  const html = page.locator('html')

  await expect(light).toHaveAttribute('aria-pressed', 'true')
  await expect(html).not.toContainClass('dark')
  await dark.click()
  await expect(html).toContainClass('dark')
  await expect(dark).toHaveAttribute('aria-pressed', 'true')
  await expect(light).toHaveAttribute('aria-pressed', 'false')

  await light.click()
  await expect(html).not.toContainClass('dark')
  await expect(light).toHaveAttribute('aria-pressed', 'true')
  await expect(dark).toHaveAttribute('aria-pressed', 'false')
})

test('Light overrides the stored dark preference', async ({ page }) => {
  await page.addInitScript(key => localStorage.setItem(key, 'dark'), preference)
  await page.goto('/settings/appearance')
  await expect(page.locator('html')).toContainClass('dark')
  await page.getByRole('button', { name: 'Light', exact: true }).click()
  await expect(page.locator('html')).not.toContainClass('dark')
  await expect.poll(() => page.evaluate(key => localStorage.getItem(key), preference)).toBe('light')
})
