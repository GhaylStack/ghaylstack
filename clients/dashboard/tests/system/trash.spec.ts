import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

const brands = 'Permissions.Catalog.Brands.Restore'
const files = 'Permissions.Files.ViewTrash'
const allSections = [
  'Permissions.Catalog.Products.Restore',
  brands,
  'Permissions.Catalog.Categories.Restore',
  'Permissions.Tickets.Restore',
  files,
]
const brandTrash = '/api/v1/catalog/brands/trash'
const deletion = {
  createdAtUtc: '2025-05-08T14:30:00Z',
  deletedOnUtc: '2025-05-10T12:40:00Z',
  deletedBy: TEST_USER.sub,
}
const brand = {
  ...deletion,
  id: 'c0a80150-d81f-413b-bfae-f3a9ad6488d2',
  name: 'Palm Stationery',
  slug: 'palm-stationery',
}
const product = {
  ...deletion,
  id: '705bdc20-309d-455e-8e08-83a6864526e1',
  name: 'Ochre sketchbook',
  slug: 'ochre-sketchbook',
  sku: 'OSK-010',
  brandId: brand.id,
  categoryId: '5693ea7b-d52e-47b6-95e7-dc3f0de75d55',
  price: { amount: 19, currency: 'OMR' },
  stock: 12,
  images: [],
  isActive: false,
}

async function openTrash(page: Page, grants = allSections, products = [product]) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await mockJsonResponse(page, '**/api/v1/identity/permissions', grants, { method: 'GET' })
  await mockJsonResponse(page, '**/api/v1/catalog/products/trash*', paged(products), { method: 'GET' })
  await mockJsonResponse(page, `**${brandTrash}*`, paged([brand]), { method: 'GET' })
  await page.goto('/system/trash')
  return page.getByRole('navigation', { name: 'Trash sections', exact: true })
}

async function expectBrand(page: Page) {
  await expect(page.getByText(brand.name, { exact: true })).toBeVisible()
  await expect(page.getByText('1 brands in trash', { exact: true })).toBeVisible()
}

test('the bin initially offers to restore the one deleted product', async ({ page }) => {
  const sections = await openTrash(page)
  await expect(sections.getByRole('button', { name: 'Products', pressed: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Recycle bin', level: 1, exact: true })).toBeVisible()
  await expect(page.getByText(product.name, { exact: true })).toBeVisible()
  await expect(page.getByText('1 products in trash', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Restore', exact: true })).toBeVisible()
})

test('an empty Products bin offers a way back to products', async ({ page }) => {
  await openTrash(page, allSections, [])
  await expect(page.getByRole('heading', { name: 'The products trash is empty', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Back to products', exact: true })).toBeVisible()
})

test('switching from Products to Brands loads the brand bin', async ({ page }) => {
  const sections = await openTrash(page)
  await expect(page.getByRole('heading', { name: 'Recycle bin', level: 1, exact: true })).toBeVisible()
  await expect(page.getByText(product.name, { exact: true })).toBeVisible()
  await Promise.all([
    page.waitForRequest(r => r.method() === 'GET' && new URL(r.url()).pathname === brandTrash),
    sections.getByRole('button', { name: 'Brands', exact: true }).click(),
  ])
  await expect(sections.getByRole('button', { name: 'Brands', pressed: true })).toBeVisible()
  await expectBrand(page)
})

test('brand and file grants expose only those sections and default to Brands', async ({ page }) => {
  const sections = await openTrash(page, [brands, files])
  await expect(sections).toBeVisible()
  await expect(sections.getByRole('button')).toHaveCount(2)
  await expect(sections.getByRole('button', { name: 'Brands', pressed: true })).toBeVisible()
  await expect(sections.getByRole('button', { name: 'Files' })).toBeVisible()
  for (const name of ['Products', 'Categories', 'Tickets']) {
    await expect(sections.getByRole('button', { name })).toHaveCount(0)
  }
  await expectBrand(page)
})

test('a user without trash grants sees no recycle bins or section navigation', async ({ page }) => {
  const sections = await openTrash(page, [])
  await expect(page.getByRole('heading', { name: /no recycle bins/i })).toBeVisible()
  await expect(sections).toHaveCount(0)
})
