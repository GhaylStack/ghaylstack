import { expect, test, type Locator, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks, paged } from '../helpers/shell-mocks'

const ticket = {
  id: '2b99d651-d7e7-403b-bc13-fb45c5a32bd1',
  number: 'TK-48',
  title: 'Dashboard chart loses its legend',
  description: 'The daily count is missing a label.',
  priority: 'High',
  status: 'Open',
  assigneeUserId: null,
  createdBy: TEST_USER.sub,
  createdAt: '2026-08-04T09:30:00Z',
  comments: [],
  attachments: [],
}
const member = {
  ...DEFAULT_PROFILE,
  id: '9e5059dc-2c64-45ab-b460-48eca4a97014',
  userName: 'mira',
  firstName: 'Mira',
  lastName: 'Nadir',
  email: 'mira.nadir@example.test',
}
const teammate = {
  ...DEFAULT_PROFILE,
  id: '58507909-3047-4c14-9961-6753d5b93e5a',
  userName: 'oliver',
  firstName: 'Oliver',
  lastName: 'Nadir',
  email: 'oliver.nadir@example.test',
}
const fullName = `${member.firstName} ${member.lastName}`
const detail = `/api/v1/tickets/${ticket.id}`
const lookup = '/api/v1/identity/users/search'

async function openAssignment(page: Page) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, [
    'Permissions.Tickets.View',
    'Permissions.Tickets.Assign',
    'Permissions.Users.View',
  ])
  await mockJsonResponse(page, `**${detail}`, ticket)
  await mockJsonResponse(page, `**${detail}/comments**`, [])
  await mockJsonResponse(page, '**/api/v1/identity/profile', DEFAULT_PROFILE)
  await mockJsonResponse(page, `**${lookup}**`, paged([member, teammate]))
  await mockJsonResponse(page, `**${detail}/assign`, null, { method: 'POST' })
  await page.goto(`/tickets/${ticket.id}`)
  await page.getByRole('button', { name: 'Assign', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Assign', exact: true })
  await expect(dialog).toBeVisible()
  return dialog
}

function searchBox(dialog: Locator) {
  return dialog.getByPlaceholder(/search by name or email/i)
}

async function searchMembers(dialog: Locator) {
  const page = dialog.page()
  const results = dialog.getByRole('listbox')
  await expect(results).toBeHidden()
  const [request] = await Promise.all([
    page.waitForRequest(request => new URL(request.url()).pathname === lookup, { timeout: 3000 }),
    // A burst of keystrokes should issue the first lookup for the complete term.
    searchBox(dialog).pressSequentially(member.lastName),
    expect(results).toBeVisible({ timeout: 3000 }),
  ])
  expect(request.method()).toBe('GET')
  expect(new URL(request.url()).searchParams.getAll('Search')).toEqual([member.lastName])
  const first = results.getByRole('option').first()
  await expect(first).toContainText(fullName)
  await expect(first).toContainText(member.email)
  return first
}

async function chooseMember(dialog: Locator) {
  const option = await searchMembers(dialog)
  await option.click()
  await expect(dialog.getByRole('listbox')).toBeHidden()
  await expect(dialog.getByText(fullName, { exact: true })).toBeVisible()
  await expect(dialog.getByText(member.email, { exact: true })).toBeVisible()
  const clear = dialog.getByRole('button', { name: 'Clear selection', exact: true })
  await expect(clear).toBeVisible()
  return clear
}

async function save(dialog: Locator, expectedId: string | null) {
  const [request] = await Promise.all([
    dialog.page().waitForRequest(request => new URL(request.url()).pathname === `${detail}/assign`),
    dialog.getByRole('button', { name: 'Save assignment', exact: true }).click(),
  ])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toHaveProperty('assigneeUserId', expectedId)
}

test('Assign offers a name or email search', async ({ page }) => {
  const dialog = await openAssignment(page)
  await expect(searchBox(dialog)).toBeVisible()
  await expect(dialog.getByText(/^Search by name or email\./)).toBeVisible()
})

test('the debounced results identify the first member by name and address', async ({ page }) => {
  const dialog = await openAssignment(page)
  await searchMembers(dialog)
})

test('choosing an option replaces the results with a removable member', async ({ page }) => {
  const dialog = await openAssignment(page)
  await chooseMember(dialog)
})

test('saving the member posts that exact user ID', async ({ page }) => {
  const dialog = await openAssignment(page)
  await chooseMember(dialog)
  await save(dialog, member.id)
})

test('clearing a selection submits an explicit null assignee', async ({ page }) => {
  const dialog = await openAssignment(page)
  const clear = await chooseMember(dialog)
  await clear.click()
  await expect(searchBox(dialog)).toBeVisible()
  await expect(dialog.getByText(member.email, { exact: true })).toBeHidden()
  await save(dialog, null)
})
