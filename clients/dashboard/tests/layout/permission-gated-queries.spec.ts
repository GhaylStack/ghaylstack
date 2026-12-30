import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const gates = [
  ['/api/v1/notifications/unread-count', 'Permissions.Notifications.Inbox.View'],
  ['/api/v1/chat/channels', 'Permissions.Chat.Channels.View'],
  ['/api/v1/billing/usage', 'Permissions.Billing.View'],
] as const

async function openDashboard(page: Page, permissions: string[]) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/identity/permissions', permissions)

  const calls = new Map<string, number>(gates.map(([path]) => [path, 0]))
  page.on('request', request => {
    const { pathname } = new URL(request.url())
    const previous = calls.get(pathname)
    if (previous !== undefined) calls.set(pathname, previous + 1)
  })
  // The shell must have consumed this test's grant response before absence checks.
  await Promise.all([
    page.waitForResponse('**/api/v1/identity/permissions'),
    page.goto('/'),
  ])
  return (path: string) => calls.get(path) ?? 0
}

test('a restricted dashboard makes no inbox, channel or usage queries', async ({ page }) => {
  const count = await openDashboard(page, [])
  for (const name of ['No access to audits', 'No access to usage']) {
    await expect(page.getByRole('heading', { level: 2, name, exact: true })).toBeVisible()
  }
  for (const name of ['Notifications', 'Chat']) {
    await expect(page.getByRole('button', { name, exact: true, includeHidden: true })).toHaveCount(0)
  }
  for (const [path] of gates) {
    expect(count(path), path).toBe(0)
  }
})

test('each permitted widget queries its service', async ({ page }) => {
  const count = await openDashboard(page, gates.map(([, grant]) => grant))
  for (const name of ['Notifications', 'Chat']) {
    await expect(page.getByRole('button', { name, exact: true })).toBeVisible()
  }
  await expect(page.getByRole('heading', {
    level: 2, name: 'No usage captured yet', exact: true,
  })).toBeVisible()
  for (const [path] of gates) {
    await expect.poll(() => count(path), { message: path }).toBeGreaterThan(0)
  }
})
