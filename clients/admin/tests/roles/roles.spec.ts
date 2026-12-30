import { expect, test, type Page, type Request } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const roleAccess = [
  'Permissions.Roles.View',
  'Permissions.Roles.Create',
  'Permissions.Roles.Update',
  'Permissions.RoleClaims.View',
  'Permissions.RoleClaims.Update',
]
const manager = {
  id: 'bundle-manager',
  name: 'Manager',
  description: 'Review the membership directory and its roles',
  isSystem: false,
  permissions: ['Permissions.Users.View', 'Permissions.Roles.View'],
}
const roles = [
  { id: 'bundle-admin', name: 'Admin', description: 'Administration', isSystem: true },
  { id: 'bundle-basic', name: 'Basic', description: 'Standard access', isSystem: true },
  manager,
]
const registry = '/api/v1/identity/roles'
const grants = `/api/v1/identity/${manager.id}/permissions`

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/**', route => {
    const request = route.request()
    throw new Error(`Unexpected API call: ${request.method()} ${new URL(request.url()).pathname}`)
  })
  await seedAuthedSession(page, { ...TEST_USER, permissions: roleAccess })
  await installAdminShellMocks(page, roleAccess)
  await mockJsonResponse(page, `**${registry}`, roles, { method: 'GET' })
  await mockJsonResponse(page, `**${grants}`, manager, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/identity/role-support/permissions', [
    ...manager.permissions, 'Permissions.Users.Create', 'Permissions.Sessions.View',
  ], { method: 'GET' })
})

async function newRole(page: Page) {
  const creations: Request[] = []
  page.on('request', request => {
    if (request.method() === 'POST' && new URL(request.url()).pathname === registry) {
      creations.push(request)
    }
  })
  await mockJsonResponse(page, `**${registry}`, JSON.stringify('bundle-created'), { method: 'POST' })
  await page.goto('/roles')
  await page.getByRole('button', { name: 'New role', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'New role', exact: true })
  return {
    creations,
    dialog,
    name: dialog.getByRole('textbox', { name: 'Name', exact: true }),
    description: dialog.getByRole('textbox', { name: /^Description\b/ }),
    submit: dialog.getByRole('button', { name: 'Create role', exact: true }),
  }
}

test('the registry distinguishes system roles from the custom Manager', async ({ page }) => {
  await page.goto('/roles')
  await expect(page.getByRole('heading', { name: 'Roles', level: 1, exact: true })).toBeVisible()
  const table = page.getByRole('table', { name: 'Roles' })
  await expect(table.getByRole('button', { name: 'Manager', exact: true })).toBeVisible()
  for (const name of ['Admin', 'Basic']) {
    const button = table.getByRole('button', { name: new RegExp(`^${name}\\b`) })
    await expect(button).toBeVisible()
    const row = table.getByRole('row').filter({ has: page.getByRole('button', { name }) })
    await expect(row.getByText('System', { exact: true })).toBeVisible()
  }
})

test('an empty registry explains how to bundle the first permissions', async ({ page }) => {
  await mockJsonResponse(page, `**${registry}`, [], { method: 'GET' })
  await page.goto('/roles')
  await expect(page.getByRole('heading', { name: 'No roles defined yet.', exact: true })).toBeVisible()
  await expect(page.getByText('Create your first role to start bundling permissions.', { exact: true })).toBeVisible()
})

test('the new role dialog names its fields and submit action', async ({ page }) => {
  const { dialog, name, description, submit } = await newRole(page)
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('heading', { name: 'New role', exact: true })).toBeVisible()
  await expect(name).toBeVisible()
  await expect(description).toBeVisible()
  await expect(submit).toBeVisible()
})

test('creating a role submits the supplied profile with an empty id', async ({ page }) => {
  const form = await newRole(page)
  const role = { name: 'Observer', description: 'Read the quarterly review queue' }
  await form.name.fill(role.name)
  await form.description.fill(role.description)
  await form.submit.click()
  await expect.poll(() => form.creations.length).toBe(1)
  const [request] = form.creations
  expect(request.headers().tenant).toBe(TEST_USER.tenant)
  expect(request.postDataJSON()).toMatchObject({ id: '', ...role })
})

test('a single character triggers validation without creating a role', async ({ page }) => {
  const form = await newRole(page)
  await form.name.fill('Z')
  await form.submit.click()
  await expect(form.dialog.getByRole('alert')).toHaveText('At least 2 characters.')
  await expect(form.name).toHaveAttribute('aria-invalid', 'true')
  expect(form.creations).toHaveLength(0)
})

test('Manager displays its profile and checked grants in the permission groups', async ({ page }) => {
  await page.goto(`/roles/${manager.id}`)
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: manager.name, level: 1 })).toBeVisible()
  await expect(main.getByRole('textbox', { name: 'Name', exact: true })).toHaveValue(manager.name)
  await expect(main.getByRole('heading', { name: 'Permissions', level: 2, exact: true })).toBeVisible()
  for (const name of ['Users', 'Roles', 'Sessions']) {
    await expect(main.getByRole('heading', { name, level: 3, exact: true })).toBeVisible()
  }
  await expect(main.getByText('Permissions.Users.View', { exact: true })).toBeVisible()
  await expect(main.getByRole('checkbox', { name: 'View users Permissions.Users.View', exact: true })).toBeChecked()
  await expect(main.getByRole('checkbox', { name: 'View roles Permissions.Roles.View', exact: true })).toBeChecked()
})

test('saving Create users preserves both existing Manager grants', async ({ page }) => {
  await mockJsonResponse(page, `**${grants}`, JSON.stringify(manager.id), { method: 'PUT' })
  await page.goto(`/roles/${manager.id}`)
  const create = page.getByRole('checkbox', { name: 'Create users Permissions.Users.Create', exact: true })
  await expect(create).not.toBeChecked()
  await create.check()
  const [save] = await Promise.all([
    page.waitForRequest(request => request.method() === 'PUT' && new URL(request.url()).pathname === grants),
    page.getByRole('button', { name: 'Save permissions', exact: true }).click(),
  ])
  expect(save.headers().tenant).toBe(TEST_USER.tenant)
  const body = save.postDataJSON()
  expect(body.roleId).toBe(manager.id)
  expect(body.permissions).toHaveLength(3)
  expect(body.permissions).toEqual(expect.arrayContaining([...manager.permissions, 'Permissions.Users.Create']))
})
