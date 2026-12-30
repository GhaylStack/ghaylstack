import { expect, test } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await page.goto('/settings/appearance')
})

test('the appearance panel groups personal display choices', async ({ page }) => {
  for (const name of ['Theme', 'Accent', 'Font', 'Density']) {
    const section = page.getByRole('region', { name, exact: true })
    await expect(section).toBeVisible()
    await expect(section.getByRole('heading', { name, exact: true })).toBeVisible()
  }
  const theme = page.getByRole('region', { name: 'Theme', exact: true })
  for (const name of ['Light theme', 'System theme', 'Dark theme']) {
    await expect(theme.getByRole('button', { name, exact: true })).toBeVisible()
  }
})

test('dark and light choices update the page and the selected button together', async ({ page }) => {
  const root = page.locator('html')
  const dark = page.getByRole('button', { name: 'Dark theme', exact: true })
  const light = page.getByRole('button', { name: 'Light theme', exact: true })

  await dark.click()
  await expect(root).toContainClass('dark')
  await expect(dark).toHaveAttribute('aria-pressed', 'true')

  await light.click()
  await expect(root).not.toContainClass('dark')
  await expect(light).toHaveAttribute('aria-pressed', 'true')
  await expect(dark).toHaveAttribute('aria-pressed', 'false')
})

test('the browser remembers a dark theme selection across reloads', async ({ page }) => {
  const dark = page.getByRole('button', { name: 'Dark theme', exact: true })
  await dark.click()
  await expect.poll(() => page.evaluate(() => localStorage.getItem('GhaylStack.theme'))).toBe('dark')
  await page.reload()
  await expect(dark).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('html')).toContainClass('dark')
})

test('applying a custom colour closes the picker and selects its swatch', async ({ page }) => {
  const custom = page.getByRole('button', { name: 'Custom accent' })
  await custom.click()
  const picker = page.getByRole('dialog', { name: 'Pick your brand colour' })
  await expect(picker).toBeVisible()
  const hue = picker.getByRole('slider', { name: 'Hue' })
  await expect(hue).toBeVisible()
  await expect(picker.getByRole('slider', { name: 'Saturation' })).toBeVisible()
  await hue.press('ArrowRight')
  await picker.getByRole('button', { name: 'Apply accent' }).click()
  await expect(picker).toBeHidden()
  await expect(custom).toHaveAttribute('aria-pressed', 'true')
})
