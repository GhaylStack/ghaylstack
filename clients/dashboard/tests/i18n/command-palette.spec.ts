import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

async function palette(page: Page, locale: 'ar-OM' | 'en-US') {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...DEFAULT_PROFILE, locale })
  await page.goto('/?culture=' + locale)
  const name = locale === 'ar-OM' ? 'فتح قائمة الملف الشخصي' : 'Open profile menu'
  await expect(page.getByRole('button', { name, exact: true })).toBeVisible()
  await page.keyboard.press('Control+k')
  await expect(page.getByRole('dialog')).toBeVisible()
  const search = page.getByRole('combobox')
  await expect(search).toBeVisible()
  return search
}

test('Arabic palette searches only the active set of keywords', async ({ page }) => {
  const search = await palette(page, 'ar-OM')
  const dark = page.getByRole('option', { name: 'التبديل إلى الوضع الداكن', exact: true })
  await search.fill('zzz-unmatched')
  await expect(dark).toBeHidden()
  await search.fill('ليل')
  await expect(dark).toBeVisible()
  await search.fill('night')
  await expect(dark).toBeHidden()
})

test('English palette indexes the oled keyword', async ({ page }) => {
  const search = await palette(page, 'en-US')
  const dark = page.getByRole('option', { name: 'Switch to dark', exact: true })
  await search.fill('zzz-unmatched')
  await expect(dark).toBeHidden()
  await search.fill('oled')
  await expect(dark).toBeVisible()
})
