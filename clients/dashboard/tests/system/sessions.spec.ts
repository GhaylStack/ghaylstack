import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const address = '192.0.2.73'
const sessionsPath = '/api/v1/identity/sessions'

function desktop(isCurrentSession = false) {
  const now = Date.now()
  return {
    id: '35ca288e-f8e1-47fc-a468-e72ce16a6cba',
    userId: TEST_USER.sub,
    userName: TEST_USER.firstName,
    userEmail: TEST_USER.email,
    deviceType: 'Desktop',
    operatingSystem: 'Linux',
    osVersion: '6.8',
    browser: 'Chrome',
    browserVersion: '124',
    ipAddress: address,
    isActive: true,
    isCurrentSession,
    createdAt: new Date(now - 3_600_000).toISOString(),
    lastActivityAt: new Date(now - 60_000).toISOString(),
    expiresAt: new Date(now + 3_600_000).toISOString(),
  }
}

async function openSessions(page: Page, rows: ReturnType<typeof desktop>[]) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Sessions.ViewAll', 'Permissions.Sessions.Revoke'])
  await mockJsonResponse(page, `**${sessionsPath}*`, paged(rows), { method: 'GET' })
  await page.goto('/system/sessions')
  await expect(page.getByRole('heading', { name: 'Active sessions', level: 1, exact: true })).toBeVisible()
}

test('a single active device shows its browser version and IP address', async ({ page }) => {
  await openSessions(page, [desktop()])
  const device = page.getByRole('row').filter({ hasText: address })
  await expect(device.getByRole('cell', {
    name: 'Chrome 124 · Linux 6.8 · Desktop',
    exact: true,
  })).toBeVisible()
  await expect(device.getByRole('cell', { name: address, exact: true })).toBeVisible()
  await expect(page.getByText('1 session found', { exact: true })).toBeVisible()
})

test('the current session carries the You badge', async ({ page }) => {
  await openSessions(page, [desktop(true)])
  await expect(page.getByText('You', { exact: true })).toBeVisible()
})

test('the empty state explains how sessions are created', async ({ page }) => {
  await openSessions(page, [])
  await expect(page.getByRole('heading', { name: /no active sessions/i })).toBeVisible()
  await expect(page.getByText(/sessions.*sign in/i)).toBeVisible()
})

test('including inactive devices changes the session list request', async ({ page }) => {
  await openSessions(page, [desktop()])
  await expect(page.getByText('1 session found', { exact: true })).toBeVisible()
  const [nextList] = await Promise.all([
    page.waitForRequest(request =>
      request.method() === 'GET' && new URL(request.url()).pathname === sessionsPath,
    ),
    page.getByRole('button', { name: 'Include inactive', exact: true }).click(),
  ])
  const query = new URL(nextList.url()).searchParams
  expect(query.getAll('includeInactive')).toEqual(['true'])
})
