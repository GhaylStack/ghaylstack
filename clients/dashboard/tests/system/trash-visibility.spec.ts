import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

// Independent acceptance table. Do not derive expected results from the UI's permission exports.
const sections = [
  { bit: 1, grant: 'Catalog.Products.Restore', path: 'catalog/products', label: 'Products', ar: 'المنتجات' },
  { bit: 2, grant: 'Catalog.Brands.Restore', path: 'catalog/brands', label: 'Brands', ar: 'العلامات التجارية' },
  { bit: 4, grant: 'Catalog.Categories.Restore', path: 'catalog/categories', label: 'Categories', ar: 'التصنيفات' },
  { bit: 8, grant: 'Tickets.Restore', path: 'tickets', label: 'Tickets', ar: 'التذاكر' },
  { bit: 16, grant: 'Files.ViewTrash', path: 'files', label: 'Files', ar: 'الملفات' },
] as const
const restoreFile = 32
const permissions = [...sections, { bit: restoreFile, grant: 'Files.Restore' }]

async function exercise(page: Page, mask: number, arabic: boolean) {
  const visible = sections.filter(item => mask & item.bit)
  const granted = permissions.filter(item => mask & item.bit).map(item => 'Permissions.' + item.grant)
  const name = (item: typeof sections[number]) => arabic ? item.ar : item.label
  // Exercise stale cached grants, duplicate effective grants and the wrong-case spelling.
  await seedAuthedSession(page, { ...TEST_USER, permissions: permissions.map(item => 'Permissions.' + item.grant) })
  await installShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/identity/permissions', [
    'Permissions.Files.Viewtrash', 'Files.Restore', ...granted.toReversed(), ...granted,
  ], { method: 'GET' })

  const requested: string[] = []
  const malformed: string[] = []
  await page.route(url => url.pathname.startsWith('/api/v1/') && url.pathname.endsWith('/trash'), route => {
    const url = new URL(route.request().url())
    const resource = url.pathname.slice('/api/v1/'.length, -'/trash'.length)
    requested.push(resource)
    if (route.request().method() !== 'GET' ||
      url.searchParams.get('pageNumber') !== '1' || url.searchParams.get('pageSize') !== '20') {
      malformed.push(resource)
    }
    const title = 'Deleted ' + resource
    const row = {
      id: '5c569cb8-5c3e-4b30-9910-fdeafd14dfe3',
      deletedOnUtc: '2026-01-02T00:00:00Z',
      deletedBy: TEST_USER.sub,
      ...(resource === 'files' ? { originalFileName: title } :
        resource === 'tickets' ? { title } : { name: title }),
    }
    return route.fulfill({ json: paged([row]) })
  })

  await page.goto(arabic ? '/system/trash?culture=ar-OM' : '/system/trash')
  const tabs = page.getByRole('navigation', {
    name: arabic ? 'أقسام سلة المحذوفات' : 'Trash sections', exact: true,
  })
  const entry = page.locator('aside a[href="/system/trash"]')
  if (!visible.length) {
    await expect(page.getByRole('heading', {
      name: arabic ? 'لا توجد سلال محذوفات متاحة' : 'No recycle bins available', exact: true,
    })).toBeVisible()
    await expect(tabs).toHaveCount(0)
    await expect(entry).toHaveCount(0)
    expect(requested).toEqual([])
    return
  }

  await expect(tabs.getByRole('button')).toHaveText(visible.map(name))
  await expect(entry).toBeVisible()
  if (arabic) await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
  const visited: string[] = []
  for (const [index, section] of visible.entries()) {
    const label = name(section)
    if (index > 0) await tabs.getByRole('button', { name: label, exact: true }).click()
    await expect(tabs.getByRole('button', { pressed: true })).toHaveText(label)
    await expect(page.getByText('Deleted ' + section.path, { exact: true })).toBeVisible()
    const mayRestore = section.path !== 'files' || (mask & restoreFile) !== 0
    const button = page.getByRole('button', { name: arabic ? 'استعادة' : 'Restore', exact: true })
    if (mayRestore) await expect(button).toBeEnabled()
    else await expect(button).toHaveCount(0)
    visited.push(section.path)
    expect([...new Set(requested)]).toEqual(visited)
  }
  expect(malformed).toEqual([])
}

for (let mask = 0; mask < 64; mask++) {
  test('trash grants ' + mask.toString(2).padStart(6, '0') + ' select only permitted sections', async ({ page }) => {
    await exercise(page, mask, false)
  })
}

for (const mask of [restoreFile, 16, 63]) {
  test('Arabic trash navigation preserves visibility for grant set ' + mask, async ({ page }) => {
    await exercise(page, mask, true)
  })
}
