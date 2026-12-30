import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks, paged } from '../helpers/shell-mocks'

const grants = [
  'Permissions.Users.View',
  'Permissions.Users.Create',
  'Permissions.Users.Update',
  'Permissions.Roles.View',
]
const primary = {
  ...DEFAULT_PROFILE,
  id: 'member-tide',
  firstName: 'Elio',
  lastName: 'Tide',
  email: 'elio.tide@example.test',
  userName: 'etide',
}
const secondary = {
  ...DEFAULT_PROFILE,
  id: 'member-finch',
  firstName: 'Zara',
  lastName: 'Finch',
  email: 'zara.finch@example.test',
  userName: 'zfinch',
}
const roles = [
  { id: 'role-admin', name: 'Admin' },
  { id: 'role-manager', name: 'Manager' },
]
const directory = '/identity/users'
const detail = `${directory}/${primary.id}`
const searchPath = '/api/v1/identity/users/search'

async function mockDirectory(page: Page, members = [primary, secondary]) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: grants })
  await installShellMocks(page, grants)
  await mockJsonResponse(page, '**/api/v1/identity/roles', roles, { method: 'GET' })
  await mockJsonResponse(page, `**/api/v1${detail}`, primary, { method: 'GET' })
  const assigned = roles.map(({ id, name }) => ({ roleId: id, roleName: name, enabled: true }))
  await mockJsonResponse(page, `**/api/v1${detail}/roles`, assigned, { method: 'GET' })
  await mockJsonResponse(page, `**/api/v1${detail}/sessions`, [], { method: 'GET' })
  await page.route(url => url.pathname === searchPath, route => {
    const request = route.request()
    if (request.method() !== 'GET') return route.fallback()
    const { searchParams } = new URL(request.url())
    const keyword = searchParams.get('Search')
    const result = keyword ? members.filter(member => member.userName === keyword) : members
    return route.fulfill({ json: paged(result) })
  })
}

test('the users directory displays the first member and their address', async ({ page }) => {
  await mockDirectory(page)
  await page.goto(directory)
  await expect(page.getByRole('heading', { name: 'Users 2 users', level: 1, exact: true })).toBeVisible()
  const row = page.getByRole('row').filter({ hasText: primary.email })
  await expect(row.getByText('Elio Tide', { exact: true })).toBeVisible()
  await expect(row.getByText(primary.email, { exact: true })).toBeVisible()
})

test('an empty directory invites registration of the first member', async ({ page }) => {
  await mockDirectory(page, [])
  await page.goto(directory)
  await expect(page.getByRole('heading', { name: 'No users yet', level: 2, exact: true })).toBeVisible()
  await expect(page.getByText(/register.*first member/i)).toBeVisible()
})

test('username search removes the nonmatching member from the results', async ({ page }) => {
  await mockDirectory(page)
  await page.goto(directory)
  const other = page.getByText('Zara Finch', { exact: true })
  await expect(other).toBeVisible()
  const search = page.getByRole('searchbox', { name: 'Search by name, username, or email…', exact: true })
  await Promise.all([
    page.waitForResponse(response => {
      const url = new URL(response.url())
      return (
        url.pathname === searchPath &&
        url.searchParams.get('Search') === primary.userName &&
        response.request().method() === 'GET' &&
        response.ok()
      )
    }),
    search.fill(primary.userName),
  ])
  await expect(other).toHaveCount(0)
  await expect(page.getByText('Elio Tide', { exact: true })).toBeVisible()
})

test('register user opens the member registration dialog', async ({ page }) => {
  await mockDirectory(page)
  await page.goto(directory)
  await page.getByRole('button', { name: 'Register user', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('heading', { name: 'Register a member', level: 2, exact: true })).toBeVisible()
  await expect(dialog.getByRole('textbox', { name: 'First name', exact: true })).toBeVisible()
  await expect(dialog.getByRole('textbox', { name: /^Username\b/ })).toBeVisible()
})

test('member detail shows the assigned roles and return link', async ({ page }) => {
  await mockDirectory(page)
  await page.goto(detail)
  await expect(page.getByRole('heading', { name: 'Elio Tide', level: 1, exact: true })).toBeVisible()
  const back = page.getByRole('link', { name: 'Back to users', exact: true })
  await expect(back).toBeVisible()
  await expect(back).toHaveAttribute('href', directory)
  const assignments = page.getByRole('region', { name: 'Role assignment' })
  for (const role of roles) {
    await expect(assignments.getByText(role.name, { exact: true })).toBeVisible()
  }
})

test('the identity card shows the selected address and username', async ({ page }) => {
  await mockDirectory(page)
  await page.goto(detail)
  const card = page.getByRole('region', { name: 'Identity card', exact: true })
  await expect(card.getByRole('heading', { name: 'Identity card', level: 2, exact: true })).toBeVisible()
  await expect(card.getByText(primary.email, { exact: true })).toBeVisible()
  await expect(page.getByText('@' + primary.userName, { exact: true })).toBeVisible()
})
