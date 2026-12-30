import { expect, test } from '@playwright/test'
import { mockProblemDetails } from '../helpers/api-mocks'
import {
  ACCESS_KEY,
  IMPERSONATED_USER,
  OPERATOR_ACTOR,
  REFRESH_KEY,
  seedImpersonationSession,
} from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

test.beforeEach(async ({ page }) => {
  const permissions = ['Permissions.Catalog.Products.View']
  await seedImpersonationSession(page, { ...IMPERSONATED_USER, permissions }, OPERATOR_ACTOR)
  await installShellMocks(page, permissions)
  await mockProblemDetails(page, '**/api/v1/catalog/products**', 401, {
    title: 'Impersonation expired',
  })
  const productPath = '/api/v1/catalog/products'
  let session: { hasAccess: boolean, hasRefresh: boolean } | undefined
  await page.route(url => url.pathname === productPath, async route => {
    // Check the fixture before the 401 can clear either slot. Keep the values in the browser.
    session = await page.evaluate(([access, refresh]) => ({
      hasAccess: localStorage.getItem(access) !== null,
      hasRefresh: localStorage.getItem(refresh) !== null,
    }), [ACCESS_KEY, REFRESH_KEY] as const)
    await route.fallback()
  })
  const [catalog] = await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === productPath),
    page.goto('/catalog/products'),
  ])
  expect(session).toEqual({ hasAccess: true, hasRefresh: false })
  expect(catalog.request().method()).toBe('GET')
  expect(catalog.status()).toBe(401)
  await expect(page).toHaveURL('/impersonation-ended')
})

test('a rejected catalog request explains why impersonation stopped', async ({ page }) => {
  await expect(page.getByRole('heading', {
    name: 'Impersonation ended', level: 1, exact: true,
  })).toBeVisible()
  await expect(page.getByText('access to this session was revoked or has expired')).toBeVisible()
})

test('returning to sign in leaves no access value behind', async ({ page }) => {
  await page.getByRole('button', { name: 'Back to sign in', exact: true }).click()
  await expect(page).toHaveURL('/login')
  expect(await page.evaluate(key => localStorage.getItem(key) === null, ACCESS_KEY)).toBe(true)
})
