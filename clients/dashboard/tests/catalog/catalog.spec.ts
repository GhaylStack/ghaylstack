import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const permissions = [
  'Permissions.Catalog.Brands.View',
  'Permissions.Catalog.Brands.Create',
  'Permissions.Catalog.Categories.View',
  'Permissions.Catalog.Categories.Create',
  'Permissions.Catalog.Products.View',
  'Permissions.Catalog.Products.Create',
  'Permissions.Catalog.Products.AdjustStock',
]

const brand = {
  id: 'e62160f1-1c62-4b09-bb4e-afe4a185d1a6',
  name: 'Harbor Ink',
  slug: 'harbor-ink',
  description: 'Stationery maker',
  logoUrl: null,
}
const category = {
  id: 'c509a655-975a-4a6e-b2e3-c5d4b61c7f1c',
  name: 'Sketchbooks',
  slug: 'sketchbooks',
  description: 'Paper for drawing',
  parentId: null,
  children: [],
}
const product = {
  id: 'ecad12b1-f6cc-4862-aa5c-92475d48abec',
  name: 'Pocket Drawing Pad',
  slug: 'pocket-drawing-pad',
  sku: 'PD-481-M',
  brandId: brand.id,
  categoryId: category.id,
  description: 'Forty blank pages',
  price: { amount: 6, currency: 'OMR' },
  stock: 25,
  isActive: true,
}

const api = '**/api/v1/catalog'
const get = { method: 'GET' }
const detailPath = `/catalog/products/${product.id}`
const productHeading = { name: `${product.name} Active`, exact: true, level: 1 }

type EmptyResult = 'brands' | 'categories' | 'products' | 'detail' | 'all lists'

async function mockCatalog(page: Page, empty?: EmptyResult) {
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installShellMocks(page, permissions)

  const brands = empty === 'brands' || empty === 'all lists' ? [] : [brand]
  const categories = empty === 'categories' || empty === 'all lists' ? [] : [category]
  const products = empty === 'products' || empty === 'all lists' ? [] : [product]
  const details = empty === 'detail' ? null : product
  await mockJsonResponse(page, `${api}/brands*`, paged(brands), get)
  await mockJsonResponse(page, `${api}/categories*`, paged(categories), get)
  await mockJsonResponse(page, `${api}/categories/tree*`, categories, get)
  await mockJsonResponse(page, `${api}/products*`, paged(products), get)
  await mockJsonResponse(page, `${api}/brands/${brand.id}`, brand, get)
  await mockJsonResponse(page, `${api}/categories/${category.id}`, category, get)
  await mockJsonResponse(page, `${api}/products/${product.id}`, details, get)
}

test('Brands lists the maker and counts one brand', async ({ page }) => {
  await mockCatalog(page)
  await page.goto('/catalog/brands')
  await expect(page.getByRole('heading', { name: 'Brands', exact: true })).toBeVisible()
  await expect(page.getByRole('row').getByText(brand.name, { exact: true })).toBeVisible()
  await expect(page.getByText('1 brand found', { exact: true })).toBeVisible()
})

test('An empty brand list prompts the first addition', async ({ page }) => {
  await mockCatalog(page, 'brands')
  await page.goto('/catalog/brands')
  await expect(page.getByRole('heading', { name: /no brands/i })).toBeVisible()
  await expect(page.getByText(/your first brand/i)).toBeVisible()
})

test('New brand requests a name and a logo URL', async ({ page }) => {
  await mockCatalog(page)
  await page.goto('/catalog/brands')
  await page.getByRole('button', { name: 'New brand' }).click()
  const editor = page.getByRole('dialog', { name: 'Add a brand' })
  await expect(editor).toBeVisible()
  await expect(editor.getByRole('textbox', { name: 'Name', exact: true })).toBeVisible()
  await expect(editor.getByRole('textbox', { name: 'Logo URL', exact: true })).toBeVisible()
})

test('Categories shows the named row and counts one category', async ({ page }) => {
  await mockCatalog(page)
  await page.goto('/catalog/categories')
  await expect(page.getByRole('heading', { name: 'Categories', exact: true })).toBeVisible()
  await expect(page.getByRole('row').getByText(category.name, { exact: true })).toBeVisible()
  await expect(page.getByText('1 category found', { exact: true })).toBeVisible()
})

test('An empty category list explains the catalog tree', async ({ page }) => {
  await mockCatalog(page, 'categories')
  await page.goto('/catalog/categories')
  await expect(page.getByRole('heading', { name: /no categories/i })).toBeVisible()
  await expect(page.getByText(/catalog.*tree/i)).toBeVisible()
})

test('New category requests a name and description', async ({ page }) => {
  await mockCatalog(page)
  await page.goto('/catalog/categories')
  await page.getByRole('button', { name: 'New category' }).click()
  const editor = page.getByRole('dialog', { name: 'Add a category' })
  await expect(editor).toBeVisible()
  await expect(editor.getByRole('textbox', { name: 'Name', exact: true })).toBeVisible()
  await expect(editor.getByRole('textbox', { name: 'Description', exact: true })).toBeVisible()
})

test('Products pairs the only product with its SKU', async ({ page }) => {
  await mockCatalog(page)
  await page.goto('/catalog/products')
  await expect(page.getByRole('heading', { name: 'Products', exact: true })).toBeVisible()
  const card = page.getByRole('article')
  await expect(card.getByText(product.name, { exact: true })).toBeVisible()
  await expect(card.getByText(product.sku, { exact: true })).toBeVisible()
  await expect(page.getByText('1 product found', { exact: true })).toBeVisible()
})

test('An empty product list explains how to create the first item', async ({ page }) => {
  await mockCatalog(page, 'products')
  await page.goto('/catalog/products')
  await expect(page.getByRole('heading', { name: /no products/i })).toBeVisible()
  await expect(page.getByText(/your first product/i)).toBeVisible()
})

test('New product requests a name and SKU', async ({ page }) => {
  await mockCatalog(page)
  await page.goto('/catalog/products')
  await page.getByRole('button', { name: 'New product' }).click()
  const editor = page.getByRole('dialog', { name: 'Add a product' })
  await expect(editor).toBeVisible()
  await expect(editor.getByRole('textbox', { name: 'Name', exact: true })).toBeVisible()
  await expect(editor.getByRole('textbox', { name: 'SKU' })).toBeVisible()
})

test('Product details identify the SKU and link back to the product list', async ({ page }) => {
  await mockCatalog(page)
  await page.goto(detailPath)
  await expect(page.getByRole('heading', productHeading)).toBeVisible()
  const identifiers = page.getByRole('region', { name: 'Identifiers' })
  await expect(identifiers.getByText(product.sku, { exact: true })).toBeVisible()
  const back = page.getByRole('link', { name: 'Back to products' })
  await expect(back).toBeVisible()
  await expect(back).toHaveAttribute('href', '/catalog/products')
})

test('Product details resolve linked names from both associated records', async ({ page }) => {
  // Only the individual GET responses contain the names. The lists and tree are empty.
  await mockCatalog(page, 'all lists')
  const [maker, family] = await Promise.all([
    page.waitForResponse(`${api}/brands/${brand.id}`),
    page.waitForResponse(`${api}/categories/${category.id}`),
    page.goto(detailPath),
  ])
  expect(maker.request().method()).toBe('GET')
  expect(family.request().method()).toBe('GET')
  await expect(page.getByRole('heading', productHeading)).toBeVisible()
  for (const [route, name] of [['brands', brand.name], ['categories', category.name]] as const) {
    const link = page.getByRole('link', { name, exact: true })
    await expect(link).toBeVisible()
    await expect(link).toHaveAttribute('href', `/catalog/${route}?search=${encodeURIComponent(name)}`)
  }
})

test('Null product details show a missing product message', async ({ page }) => {
  await mockCatalog(page, 'detail')
  await page.goto(detailPath)
  await expect(page.getByText('Product not found', { exact: true })).toBeVisible()
})
