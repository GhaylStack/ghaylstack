import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'
import { mockProblemDetails } from '../helpers/api-mocks'

const products = '/catalog/products'
const deactivation = 'Multitenancy.TenantDeactivated'
const terminalPath = '/tenant-deactivated'

async function denyProducts(page: Page, code: string, detail: string) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Catalog.Products.View'])
  await mockProblemDetails(page, '**/api/v1/catalog/products*', 403, {
    title: 'Forbidden',
    code,
    detail,
  })
}

async function openProducts(page: Page) {
  const [response] = await Promise.all([
    page.waitForResponse(r =>
      r.request().method() === 'GET' && new URL(r.url()).pathname === '/api/v1/catalog/products',
    ),
    page.goto(products),
  ])
  expect(response.status()).toBe(403)
}

test('a disabled tenant reaches the English deactivation page', async ({ page }) => {
  await denyProducts(page, deactivation, 'This workspace is no longer active.')
  await openProducts(page)
  await expect(page).toHaveURL(url => url.pathname === terminalPath)
  await expect(page.getByRole('heading', { name: 'Tenant deactivated', level: 1, exact: true })).toBeVisible()
})

test.describe('Arabic product access', () => {
  test.use({ locale: 'ar-OM' })

  test('the structured code selects the Arabic deactivation page for an Arabic detail', async ({ page }) => {
    await denyProducts(page, deactivation, 'توقّف اشتراك هذه الجهة.')
    await page.goto('/')
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    await openProducts(page)
    await expect(page).toHaveURL(url => url.pathname === terminalPath)
    await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
    await expect(page.getByRole('heading', { name: 'تم تعطيل المؤسسة', level: 1, exact: true })).toBeVisible()
  })
})

test('a product permission denial leaves the tenant active', async ({ page }) => {
  await denyProducts(page, 'Error.ForbiddenAccess', 'The product list is restricted.')
  await openProducts(page)
  const denial = page.getByRole('alert')
  await expect(denial.getByRole('heading', { name: 'You do not have access to this page.' })).toBeVisible()
  await expect(denial.getByText('403', { exact: true })).toBeVisible()
  await expect(page).toHaveURL(url => url.pathname === products)
  await expect(page).not.toHaveURL(url => url.pathname === terminalPath)
})
