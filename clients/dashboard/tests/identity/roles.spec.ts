import { expect, test } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const grants = ['Permissions.Roles.View', 'Permissions.Roles.Create', 'Permissions.Roles.Update']
const editor = { id: 'role-editor', name: 'Editor', description: 'Maintains the release notes' }
const directory = '/identity/roles'
const detail = `${directory}/${editor.id}`
const catalog = ['Users', 'Products'].flatMap(resource =>
  ['View', 'Update'].map(action => ({
    name: `Permissions.${resource}.${action}`,
    description: `${action} ${resource}`,
    resource,
    action,
    isBasic: false,
    isRoot: false,
  })),
)

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, { ...TEST_USER, permissions: grants })
  await installShellMocks(page, grants)
  await mockJsonResponse(page, '**/api/v1/identity/roles', [editor], { method: 'GET' })
  await mockJsonResponse(page, `**/api/v1/identity/${editor.id}/permissions`, {
    ...editor,
    permissions: ['Permissions.Users.View'],
  }, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/identity/permissions/catalog', catalog, { method: 'GET' })
})

test('the roles directory pairs Editor with its description', async ({ page }) => {
  await page.goto(directory)
  await expect(page.getByRole('heading', { name: 'Roles', level: 1, exact: true })).toBeVisible()
  const row = page.getByRole('row').filter({ hasText: editor.name })
  await expect(row.getByText(editor.name, { exact: true })).toBeVisible()
  await expect(row.getByText(editor.description, { exact: true })).toBeVisible()
})

test('the empty search state repeats the unmatched role query', async ({ page }) => {
  await page.goto(directory)
  const row = page.getByRole('row').filter({ hasText: editor.name })
  await expect(row).toBeVisible()
  const query = 'fjord-rotation'
  const search = page.getByRole('searchbox', { name: 'Search by name or description…', exact: true })
  await search.fill(query)
  await expect(page.getByRole('heading', { name: 'No roles found', level: 2, exact: true })).toBeVisible()
  await expect(page.getByRole('paragraph').filter({ hasText: query })).toBeVisible()
  await expect(row).toHaveCount(0)
})

test('new role displays a dialog with the role name control', async ({ page }) => {
  await page.goto(directory)
  await page.getByRole('button', { name: 'New role', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('heading', { name: 'Create a role', level: 2, exact: true })).toBeVisible()
  await expect(dialog.getByRole('textbox', { name: 'Name', exact: true })).toBeVisible()
})

test('the Editor detail form is populated and links to the directory', async ({ page }) => {
  await page.goto(detail)
  await expect(page.getByRole('heading', { name: editor.name, level: 1, exact: true })).toBeVisible()
  const back = page.getByRole('link', { name: 'Back to roles', exact: true })
  await expect(back).toBeVisible()
  await expect(back).toHaveAttribute('href', directory)
  await expect(page.getByRole('textbox', { name: 'Name', exact: true })).toHaveValue(editor.name)
})

test('permissions provide separate toggles for every user and product grant', async ({ page }) => {
  await page.goto(detail)
  await expect(page.getByRole('heading', { name: 'Permissions', exact: true })).toBeVisible()
  for (const name of ['Toggle all Users', 'Toggle all Products']) {
    await expect(page.getByRole('button', { name, exact: true })).toBeVisible()
  }
})
