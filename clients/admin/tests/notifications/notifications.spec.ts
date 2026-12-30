import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks } from '../helpers/shell-mocks'

const provisioned = {
  id: '8384ac86-82e2-4153-a95f-704da517ec42',
  title: 'Blue Heron provisioned',
  body: 'The Blue Heron workspace is ready for its first sign-in.',
  type: 'tenant.created',
  createdAtUtc: '2026-09-16T12:30:00Z',
  isRead: false,
  readAtUtc: null,
}

async function viewInbox(page: Page, notifications: typeof provisioned[]) {
  const permissions = [
    ...ADMIN_PERMS,
    'Permissions.Notifications.Inbox.View',
    'Permissions.Notifications.Inbox.MarkRead',
  ]
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, '**/api/v1/notifications/?*', notifications, { method: 'GET' })
  const unreadCount = notifications.filter(item => !item.isRead).length
  await mockJsonResponse(page, '**/api/v1/notifications/unread-count*', unreadCount, { method: 'GET' })
  await page.goto('/notifications')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Notifications', exact: true })).toBeVisible()
  return main
}

test('An empty unread inbox shows its own empty state', async ({ page }) => {
  const main = await viewInbox(page, [])
  await expect(main.getByRole('heading', { name: 'Nothing unread.', exact: true })).toBeVisible()
})

test('A provisioning notification offers a per-item read action', async ({ page }) => {
  const main = await viewInbox(page, [provisioned])
  const item = main.getByRole('article').filter({ hasText: provisioned.title })
  await expect(item.getByRole('heading', { name: provisioned.title, exact: true })).toBeVisible()
  await expect(item.getByText(provisioned.body, { exact: true })).toBeVisible()
  const markRead = item.getByRole('button', { name: 'Mark read', exact: true })
  await expect(markRead).toBeVisible()
  await expect(markRead).toBeEnabled()
})

test('The operator can find the unread filter and bulk action', async ({ page }) => {
  const main = await viewInbox(page, [provisioned])
  const markAll = main.getByRole('button', { name: 'Mark all read', exact: true })
  await expect(markAll).toBeVisible()
  await expect(markAll).toBeEnabled()
  await expect(main.getByRole('button', { name: 'Unread', exact: true })).toBeVisible()
})
