import { Buffer } from 'node:buffer'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks, paged } from '../helpers/shell-mocks'

// Single blank page, kept in memory so the preview never depends on a storage service.
const preview = Buffer.from([
  '%PDF-1.4',
  '1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj',
  '2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj',
  '3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 120 120] /Resources << >> >>\nendobj',
  'xref\n0 4',
  '0000000000 65535 f ',
  '0000000009 00000 n ',
  '0000000058 00000 n ',
  '0000000115 00000 n ',
  'trailer\n<< /Root 1 0 R /Size 4 >>\nstartxref\n203\n%%EOF\n',
].join('\n'), 'ascii')

const colleague = {
  id: 'b143554d-d6ea-4a0a-bc42-507e5d40fa30',
  firstName: 'Mina',
  lastName: 'Hill',
  userName: 'minah',
  email: 'mina@example.test',
}

const privatePdf = {
  id: '236f9d66-21d1-4248-a66f-aa71a79b03d0',
  originalFileName: 'Workshop-notes.pdf',
  contentType: 'application/pdf',
  sizeBytes: preview.length,
  createdAtUtc: '2026-05-10T09:24:00Z',
  ownerType: 'User',
  ownerId: TEST_USER.sub,
  createdByUserId: TEST_USER.sub,
  status: 'Available',
  visibility: 'Private',
}

const sharedPdf = {
  ...privatePdf,
  id: 'd37ea864-f293-40be-b9b8-f364828c8782',
  originalFileName: 'Team-handbook.pdf',
  ownerId: colleague.id,
  createdByUserId: colleague.id,
  visibility: 'Public',
}

async function mockFiles(page: Page, empty?: 'mine' | 'shared') {
  const permissions = ['Permissions.Files.Upload']
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installShellMocks(page, permissions)
  const get = { method: 'GET' }
  const files = '**/api/v1/files'
  await mockJsonResponse(page, `${files}/mine*`, paged(empty === 'mine' ? [] : [privatePdf]), get)
  await mockJsonResponse(page, `${files}/shared*`, paged(empty === 'shared' ? [] : [sharedPdf]), get)
  await mockJsonResponse(page, `**/api/v1/identity/users/${colleague.id}`, colleague, get)
  await mockJsonResponse(page, `**/api/v1/identity/users/${TEST_USER.sub}`, DEFAULT_PROFILE, get)
  await page.route('**/fixtures/preview.pdf', route =>
    route.fulfill({ body: preview, contentType: 'application/pdf' }),
  )
  for (const pdf of [privatePdf, sharedPdf]) {
    await mockJsonResponse(page, `${files}/${pdf.id}`, pdf, get)
    await mockJsonResponse(page, `${files}/${pdf.id}/url*`, { url: '/fixtures/preview.pdf' }, get)
  }
}

test('My files counts the private PDF', async ({ page }) => {
  await mockFiles(page)
  await page.goto('/files')
  await expect(page.getByRole('heading', { level: 1, name: 'Files', exact: true })).toBeVisible()
  await expect(page.getByText(privatePdf.originalFileName, { exact: true })).toBeVisible()
  const file = page.getByRole('button', { name: privatePdf.originalFileName })
  await expect(file).toHaveAccessibleName(/ Private$/)
  await expect(page.getByText('1 file', { exact: true })).toBeVisible()
})

test('The upload button announces both drag and browse actions', async ({ page }) => {
  await mockFiles(page)
  await page.goto('/files')
  await expect(page.getByRole('button', { name: 'Drop a file or click to browse' })).toBeVisible()
})

test('An empty personal library invites the first upload', async ({ page }) => {
  await mockFiles(page, 'mine')
  await page.goto('/files')
  await expect(page.getByRole('heading', { name: 'No files yet', exact: true })).toBeVisible()
  const guidance = 'Drop a file above to get started. Your uploads are private by default.'
  await expect(page.getByText(guidance, { exact: true })).toBeVisible()
})

test('Shared in tenant selects the team library and replaces personal files', async ({ page }) => {
  await mockFiles(page)
  await page.goto('/files')
  const own = page.getByText(privatePdf.originalFileName, { exact: true })
  await expect(own).toBeVisible()
  const team = page.getByRole('tab', { name: 'Shared in tenant' })
  await team.click()
  await expect(team).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByText(sharedPdf.originalFileName, { exact: true })).toBeVisible()
  const shared = page.getByRole('button', { name: sharedPdf.originalFileName })
  await expect(shared).toHaveAccessibleName(/ Public$/)
  await expect(own).toBeHidden()
})

test('The empty team library explains how public files appear', async ({ page }) => {
  await mockFiles(page, 'shared')
  await page.goto('/files')
  await page.getByRole('tab', { name: 'Shared in tenant' }).click()
  await expect(page.getByRole('heading', { name: 'Nothing shared yet', exact: true })).toBeVisible()
  const guidance = 'When a teammate flips one of their files to public, it shows up here for everyone in the tenant.'
  await expect(page.getByText(guidance, { exact: true })).toBeVisible()
})

test.describe('Arabic file details', () => {
  test.use({ locale: 'en-US', timezoneId: 'UTC' })

  test('The chosen culture controls the creation timestamp', async ({ page }) => {
    await mockFiles(page)
    await page.goto('/files?culture=ar-OM')
    const [previewUrl] = await Promise.all([
      page.waitForResponse(`**/api/v1/files/${privatePdf.id}/url*`),
      page.getByRole('button', { name: privatePdf.originalFileName }).click(),
    ])
    expect(previewUrl.ok()).toBe(true)
    const details = page.getByRole('dialog', { name: privatePdf.originalFileName, exact: true })
    await expect(details.getByText('تاريخ الإنشاء', { exact: true })).toBeVisible()
    await expect(details.getByText(/^10\/05\/2026 · (?:[01]\d|2[0-3]):[0-5]\d$/)).toBeVisible()
    // The service can run on a different origin from the dashboard in development.
    const expectedPreview = new URL('/fixtures/preview.pdf', previewUrl.url()).href
    await expect(details.getByTitle(privatePdf.originalFileName)).toHaveAttribute('src', expectedPreview)
  })
})
