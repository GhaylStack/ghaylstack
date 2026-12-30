import { randomUUID } from 'node:crypto'
import { expect, test, type Page, type Request } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks, paged } from '../helpers/shell-mocks'

const directoryAccess = [
  'Permissions.Users.Search',
  'Permissions.Users.View',
  'Permissions.Users.Create',
  'Permissions.Roles.View',
  'Permissions.UserRoles.View',
  'Permissions.Sessions.ViewAll',
  'Permissions.Sessions.View',
]
const members = [
  {
    id: 'm-cyan', firstName: 'Julep', lastName: 'Teal', userName: 'julep',
    email: 'julep@example.test', isActive: true, emailConfirmed: true,
  },
  {
    id: 'm-indigo', firstName: 'Leon', lastName: 'Indigrove', userName: 'leon.i',
    email: 'leon@example.test', isActive: false, emailConfirmed: false,
  },
]
const roles = [
  { id: 'role-admin', name: 'Admin', description: 'Tenant administration' },
  { id: 'role-manager', name: 'Manager', description: 'Review membership' },
]
const search = '/api/v1/identity/users/search'
const register = '/api/v1/identity/register'

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/**', route => {
    const request = route.request()
    throw new Error(`Unexpected API call: ${request.method()} ${new URL(request.url()).pathname}`)
  })
  await seedAuthedSession(page, { ...TEST_USER, permissions: directoryAccess })
  await installAdminShellMocks(page, directoryAccess)
  await mockJsonResponse(page, '**/api/v1/identity/roles', roles, { method: 'GET' })
  await mockJsonResponse(page, `**${search}**`, paged(members), { method: 'GET' })
  for (const member of members) {
    const profile = `**/api/v1/identity/users/${member.id}`
    await mockJsonResponse(page, profile, member, { method: 'GET' })
    await mockJsonResponse(page, `${profile}/roles`, roles.map(role => ({
      roleId: role.id, roleName: role.name, description: role.description, enabled: role.name === 'Manager',
    })), { method: 'GET' })
    const sessions = member.isActive ? [{
      id: 'device-azure', userId: member.id, browser: 'Chrome', browserVersion: '120',
      operatingSystem: 'Windows', isActive: true, ipAddress: '192.0.2.19',
      createdAt: new Date(Date.now() - 60_000).toISOString(),
      expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
    }] : []
    await mockJsonResponse(page, `${profile}/sessions`, sessions, { method: 'GET' })
  }
})

test('the tenant directory shows two distinct interactive member rows and handles', async ({ page }) => {
  await page.goto('/users')
  await expect(page.getByRole('heading', { name: 'Directory', exact: true, level: 1 })).toBeVisible()
  await expect(page.getByText('2 accounts on this tenant.', { exact: true })).toBeVisible()
  const table = page.getByRole('table', { name: 'Directory' })
  await expect(table.getByRole('row').filter({ has: page.getByRole('button') })).toHaveCount(2)
  for (const member of members) {
    const name = `${member.firstName} ${member.lastName}`
    const row = table.getByRole('row').filter({ has: page.getByRole('button', { name, exact: true }) })
    await expect(row.getByRole('button', { name, exact: true })).toBeVisible()
    await expect(row.getByText(`@${member.userName}`, { exact: true })).toBeVisible()
  }
})

test('an empty directory invites registration of the first member', async ({ page }) => {
  await mockJsonResponse(page, `**${search}**`, paged([]), { method: 'GET' })
  await page.goto('/users')
  await expect(page.getByRole('heading', { name: 'No matches.', exact: true })).toBeVisible()
  await expect(page.getByText('Register the first member to seed this tenant.', { exact: true })).toBeVisible()
})

test('a surname entered in the search box reaches the tenant search query', async ({ page }) => {
  await page.goto('/users')
  const input = page.getByRole('searchbox', { name: 'Search users' })
  await expect(input).toBeVisible()
  const term = members[1].lastName
  const [request] = await Promise.all([
    page.waitForRequest(request => {
      const url = new URL(request.url())
      return request.method() === 'GET' && url.pathname === search && url.searchParams.get('Search') === term
    }),
    input.fill(term),
  ])
  expect(request.headers().tenant).toBe(TEST_USER.tenant)
  expect(new URL(request.url()).searchParams.getAll('Search')).toEqual([term])
})

async function registration(page: Page) {
  const posts: Request[] = []
  page.on('request', request => {
    if (request.method() === 'POST' && new URL(request.url()).pathname === register) posts.push(request)
  })
  await mockJsonResponse(page, `**${register}`, JSON.stringify('m-fern'), { method: 'POST' })
  await page.goto('/users')
  await page.getByRole('button', { name: 'New user', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'New account', exact: true })
  const field = (label: string) => dialog.getByLabel(label, { exact: true })
  const fields = {
    firstName: field('First name'),
    lastName: field('Last name'),
    userName: field('Username'),
    email: field('Email'),
    password: field('Password'),
    confirmPassword: field('Confirm password'),
  }
  const submit = dialog.getByRole('button', { name: 'Create account', exact: true })
  return { dialog, fields, submit, posts }
}

test('New user opens a named account dialog with six labeled inputs', async ({ page }) => {
  const { dialog, fields, submit } = await registration(page)
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('heading', { name: 'New account', exact: true })).toBeVisible()
  for (const input of Object.values(fields)) await expect(input).toBeVisible()
  await expect(submit).toBeVisible()
})

async function submitAccount(page: Page, userName: string) {
  const form = await registration(page)
  const password = `J7!s${randomUUID()}`
  const account = {
    firstName: 'Aster', lastName: 'Fern', userName, email: 'aster@example.test',
    password, confirmPassword: password,
  }
  for (const key of Object.keys(account) as Array<keyof typeof account>) {
    await form.fields[key].fill(account[key])
  }
  await form.submit.click()
  return { ...form, account }
}

test('the register POST carries all six account values exactly', async ({ page }) => {
  const { account, posts } = await submitAccount(page, 'aster.fern')
  await expect.poll(() => posts.length).toBe(1)
  expect(posts[0].headers().tenant).toBe(TEST_USER.tenant)
  expect(posts[0].postDataJSON()).toMatchObject(account)
})

test('a leading digit blocks registration even with all other fields valid', async ({ page }) => {
  const { dialog, fields, posts } = await submitAccount(page, '5aster')
  await expect(dialog.getByRole('alert')).toContainText(/start with a letter/i)
  await expect(fields.userName).toHaveAttribute('aria-invalid', 'true')
  expect(posts).toHaveLength(0)
})

test('the selected account includes identity, assigned roles and a browser session', async ({ page }) => {
  const [member] = members
  await page.goto(`/users/${member.id}`)
  const main = page.getByRole('main')
  const name = `${member.firstName} ${member.lastName}`
  await expect(main.getByRole('heading', { name, level: 1, exact: true })).toBeVisible()
  await expect(main.getByText('Active', { exact: true }).and(page.locator(':not(article *)'))).toBeVisible()
  await expect(main.getByRole('heading', { name: 'Identity card', exact: true })).toBeVisible()
  await expect(main.getByText('Email confirmed', { exact: true })).toBeVisible()
  await expect(main.getByRole('definition').filter({ hasText: /^Yes$/ })).toBeVisible()
  await expect(main.getByRole('heading', { name: 'Role assignment', exact: true })).toBeVisible()
  for (const role of roles) await expect(main.getByText(role.name, { exact: true })).toBeVisible()
  await expect(main.getByRole('heading', { name: /\bSessions$/, level: 2 })).toBeVisible()
  await expect(main.getByRole('article').getByRole('heading', { name: 'Chrome 120 on Windows', exact: true })).toBeVisible()
})

test('a missing account shows the server’s user-not-found message', async ({ page }) => {
  const missing = members[1].id
  const detail = 'User not found in this tenant directory.'
  await mockProblemDetails(page, `**/api/v1/identity/users/${missing}`, 404, { title: 'Directory lookup failed', detail })
  await page.goto(`/users/${missing}`)
  await expect(page.getByText(detail, { exact: true })).toBeVisible()
})
