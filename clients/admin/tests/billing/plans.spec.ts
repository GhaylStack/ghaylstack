import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const plan = {
  id: 'fb7a4683-5774-4e31-ac7d-ee1386eb6b4e',
  name: 'Orbit Standard',
  key: 'orbit',
  isActive: true,
  currency: 'USD',
  monthlyBasePrice: 39,
}

async function openPlans(
  page: Page,
  plans = [plan],
  role: 'manager' | 'viewer' = 'manager',
) {
  const permissions = ['Permissions.Billing.View']
  if (role === 'manager') permissions.push('Permissions.Billing.Manage')
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await mockJsonResponse(page, '**/api/v1/billing/plans?**', plans, { method: 'GET' })
  await page.goto('/billing/plans')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'All plans', exact: true })).toBeVisible()
  return main
}

test('a manager can identify an active plan and start a new plan', async ({ page }) => {
  const main = await openPlans(page)
  const card = main.getByRole('article').filter({
    has: page.getByRole('heading', { name: plan.name, exact: true }),
  })
  await expect(card.getByText(plan.name, { exact: true })).toBeVisible()
  await expect(card.getByText(plan.key, { exact: true })).toBeVisible()
  await expect(card.getByText('Active', { exact: true })).toBeVisible()
  const create = main.getByRole('button', { name: 'New plan', exact: true })
  await expect(create).toBeVisible()
  await expect(create).toBeEnabled()
  await expect(card.getByRole('button', { name: `Edit ${plan.name}`, exact: true })).toBeVisible()
})

test('a billing viewer sees plan details without creation or editing controls', async ({ page }) => {
  const main = await openPlans(page, [plan], 'viewer')
  await expect(main.getByRole('heading', { name: plan.name, exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'New plan', exact: true, includeHidden: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: `Edit ${plan.name}`, exact: true, includeHidden: true })).toHaveCount(0)
})

test('an empty catalog prompts the operator to create the first plan', async ({ page }) => {
  const main = await openPlans(page, [])
  await expect(main.getByText(
    'No plans yet. Create your first plan to start charging tenants.',
    { exact: true },
  )).toBeVisible()
})
