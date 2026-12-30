import { Buffer } from 'node:buffer'
import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

async function upload(page: Page, failure: 'signing' | 'network' | 'forbidden') {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Files.Upload'])
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...DEFAULT_PROFILE, locale: 'ar-OM' })
  const attempts: string[] = []
  await page.route('**/api/v1/files/upload-url**', route => {
    const request = route.request()
    attempts.push('sign ' + request.method())
    if (failure === 'signing') return route.abort()
    const uploadUrl = new URL('/storage/avatar.png', request.url()).href
    return route.fulfill({
      json: { fileId: 'avatar-fixture', uploadUrl, expiresAt: new Date(Date.now() + 60000).toISOString() },
    })
  })
  await page.route('**/storage/avatar.png', route => {
    attempts.push('storage ' + route.request().method())
    return failure === 'forbidden' ? route.fulfill({ status: 403 }) : route.abort()
  })
  await page.goto('/settings/profile?culture=ar-OM')
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  await page.getByLabel('اختيار صورة', { exact: true }).setInputFiles({
    name: 'avatar.png',
    mimeType: 'image/png',
    // A locally encoded one-pixel RGB PNG.
    buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGPgCZsKAAFpAPik1rthAAAAAElFTkSuQmCC', 'base64'),
  })
  return attempts
}

test('Arabic storage network error', async ({ page }) => {
  const attempts = await upload(page, 'network')
  await expect(page.getByText('حدث خطأ في الشبكة أثناء الرفع')).toBeVisible()
  expect(attempts).toEqual(['sign POST', 'storage PUT'])
})

test('Arabic storage rejection includes the HTTP status', async ({ page }) => {
  const attempts = await upload(page, 'forbidden')
  await expect(page.getByText(/^رفض التخزين عملية الرفع.*\(403\)/)).toBeVisible()
  expect(attempts).toEqual(['sign POST', 'storage PUT'])
})

test('a signing abort exposes no browser fetch error', async ({ page }) => {
  const attempts = await upload(page, 'signing')
  await expect(page.getByText('فشل الرفع')).toBeVisible()
  await expect(page.getByText('Failed to fetch').filter({ visible: true })).toHaveCount(0)
  expect(attempts).toEqual(['sign POST'])
})
