import { Buffer } from 'node:buffer'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks } from '../helpers/shell-mocks'

const account = {
  ...ADMIN_PROFILE,
  userName: 'studio42',
  firstName: 'Dalia',
  lastName: 'Nadir',
  email: 'studio42@example.test',
  phoneNumber: '+12025550148',
}

async function openProfile(
  page: Page,
  flags = { isActive: true, emailConfirmed: true, twoFactorEnabled: false },
) {
  const permissions = [...ADMIN_PERMS, 'Permissions.Files.Upload']
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...account, ...flags })
  await page.goto('/settings/profile')
}

test('identity fields show the values from the fetched profile', async ({ page }) => {
  await openProfile(page)
  const content = page.getByRole('main')
  await expect(content.getByRole('heading', { name: 'Identity', exact: true })).toBeVisible()
  await expect(content.getByRole('heading', { name: 'Avatar', exact: true })).toBeVisible()
  for (const [label, value] of [
    ['Username', account.userName],
    ['Display name', `${account.firstName} ${account.lastName}`],
    ['Email', account.email],
    ['Phone', account.phoneNumber],
  ]) {
    const field = content.getByRole('textbox', { name: label, exact: true })
    await expect(field).toBeVisible()
    await expect(field).toHaveValue(value)
  }
})

test('active accounts with confirmed email show that 2FA is off', async ({ page }) => {
  await openProfile(page)
  const content = page.getByRole('main')
  await expect(content.getByText('Active', { exact: true })).toBeVisible()
  await expect(content.getByText('Email confirmed', { exact: true })).toBeVisible()
  await expect(content.getByText('2FA off', { exact: true })).toBeVisible()
})

test('disabled accounts can have pending email and enabled 2FA', async ({ page }) => {
  await openProfile(page, { isActive: false, emailConfirmed: false, twoFactorEnabled: true })
  const content = page.getByRole('main')
  await expect(content.getByText('Disabled', { exact: true })).toBeVisible()
  await expect(content.getByText('Email pending', { exact: true })).toBeVisible()
  await expect(content.getByText('2FA enabled', { exact: true })).toBeVisible()
})

test('avatar upload stores the permanent image address after finalization', async ({ page }) => {
  await openProfile(page)
  const fileAssetId = '22d3ca4a-b018-4c01-9f7d-5fa074d7ef94'
  const uploadUrl = new URL('/mock/upload/portrait?temporary=1', page.url()).href
  const publicUrl = new URL('/mock/avatars/portrait.png', page.url()).href
  const downloadUrl = new URL('/mock/preview/portrait?temporary=1', page.url()).href
  // A single blue pixel keeps the upload entirely in memory.
  const png = Buffer.from(
    'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGMQS54NAAGnARVKNLa6AAAAAElFTkSuQmCC',
    'base64',
  )
  const image = { name: 'portrait.png', mimeType: 'image/png', buffer: png }
  const asset = {
    id: fileAssetId,
    ownerType: 'User',
    ownerId: account.id,
    originalFileName: image.name,
    contentType: image.mimeType,
    sizeBytes: png.length,
    visibility: 'Public',
    status: 'Available',
    scanStatus: 2,
    createdAtUtc: new Date().toISOString(),
    publicUrl,
    downloadUrl,
    createdByUserId: account.id,
  }
  const calls: string[] = []
  let authorization: unknown
  let saved: unknown
  let uploaded: Buffer | null = null
  await page.route('**/api/v1/files/upload-url', route => {
    calls.push(route.request().method() + ' authorize')
    authorization = route.request().postDataJSON()
    return route.fulfill({
      json: {
        fileAssetId,
        uploadUrl,
        requiredHeaders: { 'Content-Type': image.mimeType },
        expiresAt: new Date(Date.now() + 300_000).toISOString(),
      },
    })
  })
  await page.route(uploadUrl, route => {
    calls.push(route.request().method() + ' upload')
    uploaded = route.request().postDataBuffer()
    return route.fulfill({ status: 200 })
  })
  await page.route(`**/api/v1/files/${fileAssetId}/finalize`, route => {
    calls.push(route.request().method() + ' finalize')
    return route.fulfill({ json: asset })
  })
  await page.route(`**/api/v1/files/${fileAssetId}`, route => {
    calls.push(route.request().method() + ' inspect')
    return route.fulfill({ json: asset })
  })
  await page.route('**/api/v1/identity/profile/image', route => {
    calls.push(route.request().method() + ' save')
    saved = route.request().postDataJSON()
    return route.fulfill({ status: 204 })
  })
  for (const url of [downloadUrl, publicUrl]) {
    await page.route(url, route => route.fulfill({ contentType: image.mimeType, body: png }))
  }

  const upload = page.getByRole('button', { name: 'Choose image', exact: true })
  await expect(upload).toBeVisible()
  const [chooser] = await Promise.all([page.waitForEvent('filechooser'), upload.click()])
  await chooser.setFiles(image)
  const notices = page.getByRole('region', { name: /Notifications/ })
  await expect(notices.getByText('Profile image updated', { exact: true })).toBeVisible()
  expect(calls).toEqual([
    'POST authorize',
    'PUT upload',
    'POST finalize',
    'GET inspect',
    'PUT save',
  ])
  expect(authorization).toMatchObject({
    ownerType: 'User',
    ownerId: account.id,
    fileName: image.name,
    contentType: image.mimeType,
    sizeBytes: png.length,
  })
  expect(uploaded).toEqual(png)
  expect(saved).toMatchObject({ imageUrl: publicUrl })
})
