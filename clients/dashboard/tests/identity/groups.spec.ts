import { expect, type Page } from '@playwright/test'
import type { GroupMemberDto, UserDto } from '../../src/api/identity'
import { mockJsonResponse, testWithListChecks as test } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const grants = [
  'Permissions.Groups.View',
  'Permissions.Groups.Create',
  'Permissions.Groups.Update',
  'Permissions.Groups.ManageMembers',
  'Permissions.Users.View',
  'Permissions.Roles.View',
]
const roles = [
  { id: 'role-a', name: 'Admin' },
  { id: 'role-m', name: 'Manager' },
]
const engineering = {
  id: '91371c50-6544-4f03-9a5f-05719a8d739c',
  name: 'Engineering',
  description: 'Builds and maintains the transit simulator',
  memberCount: 1,
  roleCount: 2,
  roleIds: roles.map(role => role.id),
}
const profile = {
  firstName: 'Indra',
  lastName: 'Cove',
  userName: 'icove',
  email: 'indra.cove@example.test',
}
const user = { ...profile, id: 'member-cove', isActive: true, emailConfirmed: true } satisfies UserDto
const member = { ...profile, userId: user.id, addedAt: '2026-04-01T08:00:00Z' } satisfies GroupMemberDto
const directory = '/identity/groups'
const detail = `${directory}/${engineering.id}`
const membersApi = `/api/v1${detail}/members`

async function mockGroups(page: Page, groups = [engineering], members: GroupMemberDto[] = [member]) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: grants })
  await installShellMocks(page, grants)
  await mockJsonResponse(page, '**/api/v1/identity/groups', groups, { method: 'GET' })
  await page.route(`**/api/v1${detail}`, route => {
    if (route.request().method() !== 'GET') return route.fallback()
    return route.fulfill({ json: { ...engineering, memberCount: members.length } })
  })
  await mockJsonResponse(page, `**${membersApi}`, members, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/identity/roles', roles, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/identity/users/search**', paged([user]), { method: 'GET' })
}

test('the directory describes Engineering in one row', async ({ page }) => {
  await mockGroups(page)
  await page.goto(directory)
  await expect(page.getByRole('heading', { level: 1, name: 'Groups', exact: true })).toBeVisible()
  const row = page.getByRole('row').filter({ hasText: engineering.name })
  await expect(row).toBeVisible()
  await expect(row.getByText(engineering.name, { exact: true })).toBeVisible()
  await expect(row.getByText(engineering.description, { exact: true })).toBeVisible()
})

test('an empty group directory explains why to bundle members and roles', async ({ page }) => {
  await mockGroups(page, [])
  await page.goto(directory)
  await expect(page.getByRole('heading', { level: 2, name: 'No groups yet', exact: true })).toBeVisible()
  await expect(page.getByText('Create the first group to bundle members and roles.')).toBeVisible()
})

test('new group opens the named creation form', async ({ page }) => {
  await mockGroups(page)
  await page.goto(directory)
  await page.getByRole('button', { name: 'New group', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('heading', { name: 'Create a group', level: 2, exact: true })).toBeVisible()
  await expect(dialog.getByRole('textbox', { name: 'Name', exact: true })).toBeVisible()
})

test('group detail identifies the member and links back to the directory', async ({ page }) => {
  await mockGroups(page)
  await page.goto(detail)
  await expect(page.getByRole('heading', { level: 1, name: engineering.name, exact: true })).toBeVisible()
  const back = page.getByRole('link', { name: 'Back to groups', exact: true })
  await expect(back).toBeVisible()
  await expect(back).toHaveAttribute('href', directory)
  await expect(page.getByText('Indra Cove', { exact: true })).toBeVisible()
})

test('removing a member targets the selected user and leaves the other member in place', async ({ page }) => {
  const other = {
    userId: 'member-brook', firstName: 'Ari', lastName: 'Brook', email: 'ari.brook@example.test',
    addedAt: '2026-04-02T08:00:00Z',
  } satisfies GroupMemberDto
  const members = [other, member]
  await mockGroups(page, [engineering], members)
  await page.route(`**${membersApi}/*`, route => {
    if (route.request().method() !== 'DELETE') return route.fallback()
    const path = new URL(route.request().url()).pathname
    const index = members.findIndex(row => path === `${membersApi}/${row.userId}`)
    if (index < 0) return route.fulfill({ status: 404 })
    members.splice(index, 1)
    return route.fulfill({ status: 204 })
  })

  await page.goto(detail)
  const remove = page.getByRole('button', { name: 'Remove', exact: true })
  await expect(remove).toHaveCount(2)
  await expect(page.getByText('Ari Brook', { exact: true })).toBeVisible()
  const selected = page.getByText('Indra Cove', { exact: true })
  await expect(selected).toBeVisible()
  const [request] = await Promise.all([
    page.waitForRequest(request => request.method() === 'DELETE' && request.url().includes('/identity/groups/')),
    page.locator('.apart').filter({ has: selected }).getByRole('button', { name: 'Remove', exact: true }).click(),
  ])
  expect(new URL(request.url()).pathname).toBe(`${membersApi}/${member.userId}`)
  await expect(page.getByText('Member removed', { exact: true })).toBeVisible()
  await expect(selected).toHaveCount(0)
  await expect(remove).toHaveCount(1)
  await expect(page.getByText('Ari Brook', { exact: true })).toBeVisible()
})

test('the assigned roles appear alongside a searchable member picker', async ({ page }) => {
  await mockGroups(page)
  await page.goto(detail)
  await expect(page.getByRole('heading', { name: 'Roles attached', exact: true })).toBeVisible()
  for (const role of roles) {
    await expect(page.getByText(role.name, { exact: true })).toBeVisible()
    await expect(page.getByRole('checkbox', { name: `Attach ${role.name}`, exact: true })).toBeChecked()
  }
  await page.getByRole('button', { name: 'Add members', exact: true }).click()
  const picker = page.getByRole('dialog')
  await expect(picker).toBeVisible()
  await expect(picker.getByRole('heading', {
    name: 'Pick members to add', level: 2, exact: true,
  })).toBeVisible()
  await expect(picker.getByRole('combobox', {
    name: 'Search by name, username, or email…', exact: true,
  })).toBeVisible()
})
