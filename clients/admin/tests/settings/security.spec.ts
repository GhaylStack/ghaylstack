import { randomUUID } from 'node:crypto'
import { expect, test, type Locator, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, ADMIN_PROFILE, installAdminShellMocks } from '../helpers/shell-mocks'

const changeEndpoint = '**/api/v1/identity/change-password'

async function openSecurity(page: Page, twoFactorEnabled = false) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...ADMIN_PROFILE, twoFactorEnabled })
  await page.goto('/settings/security')
}

async function openChangeDialog(page: Page) {
  await page.getByRole('button', { name: 'Change password', exact: true }).click()
  return page.getByRole('dialog')
}

function passwordValues() {
  const password = 'A3!' + randomUUID()
  const newPassword = 'B5!' + randomUUID()
  return { password, newPassword, confirmNewPassword: newPassword }
}

async function submit(dialog: Locator, values: ReturnType<typeof passwordValues>) {
  await dialog.getByLabel('Current password', { exact: true }).fill(values.password)
  await dialog.getByLabel('New password', { exact: true }).fill(values.newPassword)
  await dialog.getByLabel('Confirm new password', { exact: true }).fill(values.confirmNewPassword)
  await dialog.getByRole('button', { name: 'Update password', exact: true }).click()
}

test('password controls and two-factor setup appear for an unenrolled account', async ({ page }) => {
  await openSecurity(page)
  await expect(page.getByRole('heading', { name: 'Password', exact: true })).toBeVisible()
  await expect(page.getByText('off', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Enable two-factor', exact: true })).toBeVisible()

  const dialog = await openChangeDialog(page)
  await expect(dialog).toHaveAccessibleName('Change password')
  for (const label of ['Current password', 'New password', 'Confirm new password']) {
    await expect(dialog.getByLabel(label, { exact: true })).toBeVisible()
  }
})

test('a matching confirmation posts the three typed values and displays success', async ({ page }) => {
  await mockJsonResponse(page, changeEndpoint, null, { method: 'POST' })
  await openSecurity(page)
  const values = passwordValues()
  const dialog = await openChangeDialog(page)
  const [request] = await Promise.all([page.waitForRequest(changeEndpoint), submit(dialog, values)])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toMatchObject(values)
  await expect(page.getByText(/password changed/i)).toBeVisible()
})

test('a mismatched confirmation stays in the dialog without a password request', async ({ page }) => {
  let posts = 0
  await page.route(changeEndpoint, route => {
    if (route.request().method() === 'POST') posts++
    return route.fulfill({ status: 204 })
  })
  await openSecurity(page)
  const dialog = await openChangeDialog(page)
  await submit(dialog, { ...passwordValues(), confirmNewPassword: 'C7!' + randomUUID() })
  const error = dialog.getByRole('alert')
  await expect(error).toHaveText('Passwords don\'t match.')
  await expect(error).toBeVisible()
  expect(posts).toBe(0)
})

test('an enrolled account shows the enabled status and the disable action', async ({ page }) => {
  await openSecurity(page, true)
  await expect(page.getByText('enabled', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Disable two-factor', exact: true })).toBeVisible()
})

test('the operator is told when the current password is rejected', async ({ page }) => {
  await mockProblemDetails(page, changeEndpoint, 400, {
    title: 'Request rejected',
    detail: 'The current password is incorrect.',
  })
  await openSecurity(page)
  const dialog = await openChangeDialog(page)
  const [request] = await Promise.all([
    page.waitForRequest(changeEndpoint),
    submit(dialog, passwordValues()),
  ])
  expect(request.method()).toBe('POST')
  const notice = dialog.getByRole('alert')
  await expect(notice).toBeVisible()
  await expect(notice).toContainText('The current password is incorrect.')
})
