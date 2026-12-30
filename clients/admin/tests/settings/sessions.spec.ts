import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks } from '../helpers/shell-mocks'

const otherId = '8426bea8-45ef-473f-b99a-42cae747d842'
const devices = [
  {
    id: '48232495-6305-4eea-8028-121459076b8b',
    isActive: true,
    isCurrentSession: true,
    browser: 'Chrome 120',
    operatingSystem: 'Windows',
    ipAddress: '192.0.2.71',
  },
  {
    id: otherId,
    isActive: true,
    isCurrentSession: false,
    browser: 'Safari 17',
    operatingSystem: 'iOS',
    ipAddress: '192.0.2.75',
  },
]

async function openSessions(page: Page, sessions = devices) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/identity/sessions/me', sessions)
  await page.goto('/settings/sessions')
}

function sessionCard(page: Page, deviceName: string) {
  const title = page.getByRole('heading', { name: deviceName, exact: true })
  return page.getByRole('article').filter({ has: title })
}

function revokeOtherDevice(page: Page) {
  return sessionCard(page, 'Safari 17 on iOS').getByRole('button', { name: 'Revoke', exact: true })
}

test('the current desktop and a second mobile session are identifiable', async ({ page }) => {
  await openSessions(page)
  await expect(page.getByRole('heading', { name: 'Active sessions', exact: true })).toBeVisible()
  const current = sessionCard(page, 'Chrome 120 on Windows')
  await expect(current.getByText('This device', { exact: true })).toBeVisible()
  await expect(page.getByText('This device', { exact: true })).toHaveCount(1)
  await expect(page.getByText('Chrome 120 on Windows', { exact: true })).toBeVisible()
  await expect(page.getByText('Safari 17 on iOS', { exact: true })).toBeVisible()
})

test('an operator can choose one remote device or all other devices', async ({ page }) => {
  await openSessions(page)
  await expect(revokeOtherDevice(page)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Revoke', exact: true })).toHaveCount(1)
  await expect(page.getByRole('button', { name: 'Sign out everywhere else', exact: true })).toBeVisible()
})

test('revoking the other device sends its session ID and confirms the action', async ({ page }) => {
  await openSessions(page)
  const endpoint = `**/api/v1/identity/sessions/${otherId}`
  await page.route(endpoint, route => route.fulfill({ status: 204 }))
  const [request] = await Promise.all([
    page.waitForRequest(endpoint),
    revokeOtherDevice(page).click(),
  ])
  expect(request.method()).toBe('DELETE')
  await expect(page.getByText(/session revoked/i)).toBeVisible()
})

test('an empty list explains its state and omits bulk sign-out', async ({ page }) => {
  await openSessions(page, [])
  await expect(page.getByRole('heading', { name: 'Active sessions', exact: true })).toBeVisible()
  await expect(page.getByText(/no active sessions/i)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Sign out everywhere else', exact: true })).toHaveCount(0)
})
