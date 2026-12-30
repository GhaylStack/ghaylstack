import { Buffer } from 'node:buffer'
import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks } from '../helpers/shell-mocks'

const permissions = [...ADMIN_PERMS, 'Permissions.Files.Upload']

async function upload(page: Page, outcome: 'abort' | 'reject' | 'signing error') {
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  const calls: string[] = []
  const target = '/local-storage/avatar.png'
  await page.route('**/api/v1/files/upload-url**', route => {
    calls.push('sign ' + route.request().method())
    if (outcome === 'signing error') return route.abort('failed')
    return route.fulfill({
      json: {
        uploadUrl: new URL(target, route.request().url()).href,
        fileId: 'local-image',
        objectKey: 'avatar.png',
      },
    })
  })
  await page.route('**' + target, route => {
    calls.push('storage ' + route.request().method())
    return outcome === 'reject' ? route.fulfill({ status: 403 }) : route.abort('failed')
  })

  await page.goto('/settings/profile?culture=ar-OM')
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
  const chooser = page.waitForEvent('filechooser')
  await page.getByText('اختيار صورة', { exact: true }).click()
  await (await chooser).setFiles({
    name: 'avatar.png',
    mimeType: 'image/png',
    buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=', 'base64'),
  })
  return calls
}

test('aborted object storage PUT explains the network error in Arabic', async ({ page }) => {
  const calls = await upload(page, 'abort')
  await expect(page.getByText('حدث خطأ في الشبكة أثناء الرفع.', { exact: true })).toBeVisible()
  expect(calls).toEqual(['sign POST', 'storage PUT'])
})

test('storage rejection reports its HTTP status in Arabic', async ({ page }) => {
  const calls = await upload(page, 'reject')
  await expect(page.getByText(/^رفض التخزين عملية الرفع.*\(403\)/)).toBeVisible()
  expect(calls).toEqual(['sign POST', 'storage PUT'])
})

test('interrupted signing reports an Arabic failure before any storage request', async ({ page }) => {
  const calls = await upload(page, 'signing error')
  await expect(page.getByText('فشل الرفع', { exact: true })).toBeVisible()
  await expect(page.getByText(/Failed to fetch/).filter({ visible: true })).toHaveCount(0)
  expect(calls).toEqual(['sign POST'])
})
