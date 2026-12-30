import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const channel = {
  id: 'b9c154d8-1609-4440-bec6-47028b7c4705',
  name: 'engineering',
  type: 'Channel',
  description: 'Build and release discussions',
  isArchived: false,
  unreadCount: 0,
  members: [{ userId: TEST_USER.sub, role: 'Member' }],
}
const handoff = {
  id: 'fbfda06e-a908-48a5-93c6-d0cd10c16913',
  channelId: channel.id,
  authorUserId: TEST_USER.sub,
  body: 'The staging build is ready for review.',
  sentAtUtc: '2026-07-15T12:20:00Z',
  reactions: [],
  attachments: [],
}

async function visitChat(page: Page, state: 'rail' | 'history' | 'empty' | 'no-channels') {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Chat.Messages.Send'])

  const root = '/api/v1/chat/channels'
  const detail = `**${root}/${channel.id}`
  const channels = state === 'no-channels' ? [] : [channel]
  await page.route(url => url.pathname === root, route => route.fulfill({ json: channels }))
  await mockJsonResponse(page, detail, channel)
  await mockJsonResponse(page, `${detail}/messages**`, state === 'history' ? [handoff] : [])
  await mockJsonResponse(page, `${detail}/pinned**`, [])
  await mockJsonResponse(page, `${detail}/read`, null)
  await mockJsonResponse(page, `**/api/v1/identity/users/${TEST_USER.sub}`, DEFAULT_PROFILE)

  const selected = state === 'history' || state === 'empty'
  await page.goto(selected ? `/chat/${channel.id}` : '/chat')
}

function composer(page: Page) {
  return page.getByRole('textbox', { name: 'Message channel engineering', exact: true })
}

test('the conversation rail names the engineering channel', async ({ page }) => {
  await visitChat(page, 'rail')
  const rail = page.getByRole('complementary', { name: 'Chat', exact: true })
  await expect(rail.getByRole('heading', { name: /^Chat\b/ })).toBeVisible()
  await expect(rail.getByRole('button', { name: channel.name, exact: true })).toBeVisible()
})

test('the selected conversation renders the known handoff verbatim', async ({ page }) => {
  await visitChat(page, 'history')
  const log = page.getByRole('log', { name: 'Channel messages' })
  await expect(log.getByText(handoff.body, { exact: true })).toBeVisible()
})

test('the sender can compose a message for engineering', async ({ page }) => {
  await visitChat(page, 'history')
  await expect(composer(page)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Send message', exact: true })).toBeVisible()
})

test('an empty conversation still has its own composer', async ({ page }) => {
  await visitChat(page, 'empty')
  await expect(page.getByRole('heading', { name: 'No messages yet', exact: true })).toBeVisible()
  await expect(composer(page)).toBeVisible()
})

test('a member with no channels sees the conversation prompt and explanation', async ({ page }) => {
  await visitChat(page, 'no-channels')
  await expect(page.getByRole('heading', { name: 'Pick a conversation' })).toBeVisible()
  const rail = page.getByRole('complementary', { name: 'Chat', exact: true })
  await expect(rail.getByText('No channels yet.', { exact: true })).toBeVisible()
})
