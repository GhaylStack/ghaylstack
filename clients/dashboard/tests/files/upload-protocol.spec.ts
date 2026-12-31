import { Buffer } from 'node:buffer'
import { expect, test } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const file = { name: 'notes.TXT', mimeType: 'text/plain', buffer: Buffer.from('synthetic notes') }
const assetId = 'd59b95e6-3725-4a76-813a-116265cfe5ad'
const sign = '**/api/v1/files/upload-url'
const put = '**/storage/notes'
const finalize = `**/api/v1/files/${assetId}/finalize`

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Files.Upload'])
  await mockJsonResponse(page, '**/api/v1/files/mine*', paged([]))
  await page.goto('/files')
  await expect(page.getByRole('heading', { name: 'No files yet' })).toBeVisible()
  await mockJsonResponse(page, sign, {
    fileAssetId: assetId, uploadUrl: new URL('/storage/notes', page.url()).href,
    requiredHeaders: { 'X-Upload-Part': 'whole' }, expiresAt: new Date(Date.now() + 60_000).toISOString(),
  })
})

test('private uploads keep API headers off storage and wait for finalization before reporting success', async ({ page }) => {
  await page.route(put, route => route.fulfill({ status: 204 }))
  let release!: () => void
  const pending = new Promise<void>(resolve => { release = resolve })
  await page.route(finalize, async route => {
    await pending
    await route.fulfill({ json: {
      id: assetId, originalFileName: file.name, contentType: file.mimeType, sizeBytes: file.buffer.length,
      ownerType: 'MyFiles', visibility: 'Private', status: 'Available', scanStatus: 0,
      createdByUserId: TEST_USER.sub, createdAtUtc: new Date().toISOString(),
    } })
  })
  const progress = page.getByRole('progressbar', { name: 'Upload progress' })
  try {
    const [signing, storage, completion] = await Promise.all([
      page.waitForRequest(sign), page.waitForRequest(put), page.waitForRequest(finalize),
      page.getByLabel('Drop a file or click to browse').setInputFiles(file),
    ])
    expect([signing.method(), storage.method(), completion.method()]).toEqual(['POST', 'PUT', 'POST'])
    expect(signing.postDataJSON()).toEqual({
      ownerType: 'MyFiles', ownerId: null, fileName: file.name, contentType: file.mimeType,
      sizeBytes: file.buffer.length, visibility: 'Private', category: 'Document',
    })
    expect(signing.headers().tenant).toBe(TEST_USER.tenant)
    expect(completion.headers().tenant).toBe(TEST_USER.tenant)
    expect(storage.headers()['x-upload-part']).toBe('whole')
    expect(storage.headers().tenant).toBeUndefined()
    expect(storage.headers().authorization).toBeUndefined()
    expect(storage.headers()['content-type']).toBe(file.mimeType)
    await expect(page.getByText('Finalizing…', { exact: true })).toBeVisible()
    await expect(progress).toHaveAttribute('value', '99')
  } finally {
    release()
  }
  await expect(progress).toHaveAttribute('value', '100')
  await expect(page.getByText('Uploaded ' + file.name, { exact: true })).toBeVisible()
})

test('cancelling a pending storage transfer skips finalization and dismissal clears progress', async ({ page }) => {
  let release!: () => void
  const pending = new Promise<void>(resolve => { release = resolve })
  let finalized = false
  await page.route(finalize, route => {
    finalized = true
    return route.fulfill({ status: 400 })
  })
  await page.route(put, async route => {
    await pending
    await route.fulfill({ status: 204 })
  })
  try {
    await Promise.all([
      page.waitForRequest(put),
      page.getByLabel('Drop a file or click to browse').setInputFiles(file),
    ])
    await page.getByRole('button', { name: 'Cancel', exact: true }).click()
    await expect(page.getByRole('alert').filter({ hasText: 'Upload cancelled.' })).toBeVisible()
  } finally {
    release()
  }
  await page.getByRole('button', { name: 'Dismiss', exact: true }).click()
  await expect(page.getByRole('progressbar', { name: 'Upload progress' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Drop a file/ })).toBeEnabled()
  expect(finalized).toBe(false)
})

test('an unsafe signed header stops the transfer before contacting storage', async ({ page }) => {
  await mockJsonResponse(page, sign, {
    fileAssetId: assetId, uploadUrl: new URL('/storage/notes', page.url()).href,
    requiredHeaders: { TeNaNt: 'synthetic' }, expiresAt: new Date(Date.now() + 60_000).toISOString(),
  })
  const attempts: string[] = []
  for (const target of [put, finalize]) {
    await page.route(target, route => {
      attempts.push(route.request().method())
      return route.fulfill({ status: 400 })
    })
  }
  await page.getByLabel('Drop a file or click to browse').setInputFiles(file)
  await expect(page.getByRole('alert').filter({ hasText: 'Network error during upload.' })).toBeVisible()
  expect(attempts).toEqual([])
})
