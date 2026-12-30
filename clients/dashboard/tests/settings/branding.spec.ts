import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'
import { THEME } from '../helpers/tenant-theme'

const view = 'Permissions.Tenants.ViewTheme'
const update = 'Permissions.Tenants.UpdateTheme'
const endpoint = '**/api/v1/tenants/theme'
const branding = '/settings/branding'
const color = '#123ABC'

function lightPrimary(page: Page) {
  return page.getByRole('region', { name: 'Light palette' })
    .getByRole('textbox', { name: 'Primary color', exact: true })
}

async function openEditor(page: Page, options: { denySave?: boolean } = {}) {
  await installShellMocks(page, [view, update])
  if (options.denySave) await mockProblemDetails(page, endpoint, 403, { title: 'Forbidden' })
  await mockJsonResponse(page, endpoint, THEME, { method: 'GET' })
  await page.goto(branding)
}

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
})

test('saving an edited light palette submits the new primary colour', async ({ page }) => {
  await openEditor(page)
  for (const name of ['Branding', 'Light palette', 'Dark palette']) {
    await expect(page.getByRole('heading', { name, exact: true })).toBeVisible()
  }
  const input = lightPrimary(page)
  await expect(input).toHaveValue(THEME.lightPalette.primary)
  await input.fill(color)
  await expect(page.getByText(/unsaved/i)).toBeVisible()

  const edited = { ...THEME, isDefault: false, lightPalette: { ...THEME.lightPalette, primary: color } }
  await mockJsonResponse(page, endpoint, edited, { method: 'PUT' })
  const submission = page.waitForRequest(request =>
    request.method() === 'PUT' && new URL(request.url()).pathname === '/api/v1/tenants/theme',
  )
  await page.getByRole('button', { name: 'Save branding' }).click()
  const payload: unknown = (await submission).postDataJSON()
  expect(payload).not.toBeNull()
  expect(payload).toMatchObject({ lightPalette: { primary: color } })
  await expect(page.getByText(/branding saved/i)).toBeVisible()
})

test('resetting the tenant theme posts to the reset endpoint and confirms success', async ({ page }) => {
  await openEditor(page)
  await mockJsonResponse(page, endpoint + '/reset', THEME, { method: 'POST' })
  const submitted = page.waitForRequest(endpoint + '/reset')
  await page.getByRole('button', { name: 'Reset branding to defaults' }).click()
  expect((await submitted).method()).toBe('POST')
  await expect(page.getByText(/branding reset/i)).toBeVisible()
})

test('a profile with view permission alone has no branding navigation', async ({ page }) => {
  await installShellMocks(page, [view])
  await mockJsonResponse(page, endpoint, THEME, { method: 'GET' })
  await page.goto('/settings/profile')
  await expect(page.getByRole('link', { name: 'Profile', exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Branding', exact: true })).toHaveCount(0)
})

test('denied edits retain the submitted colour in the visible field', async ({ page }) => {
  await openEditor(page, { denySave: true })
  const input = lightPrimary(page)
  await input.fill(color)
  const rejected = page.waitForResponse(endpoint)
  await page.getByRole('button', { name: 'Save branding' }).click()
  const response = await rejected
  expect(response.request().method()).toBe('PUT')
  expect(response.status()).toBe(403)
  await expect(page.getByText(/failed to save|save failed/i)).toBeVisible()
  await expect(input).toBeVisible()
  await expect(input).toHaveValue(color)
})

test('an unreadable theme surfaces a failure and an explanation', async ({ page }) => {
  await installShellMocks(page, [view, update])
  await mockProblemDetails(page, endpoint, 500, { title: 'Could not load theme' })
  await page.goto(branding)
  const alert = page.getByRole('main').getByRole('alert')
  await expect(alert.getByText('Failure', { exact: true })).toBeVisible()
  await expect(alert.getByText(/could not load theme/i)).toBeVisible()
})
