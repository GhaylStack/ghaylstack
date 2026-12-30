import { expect, test, type Page, type Request } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks, paged } from '../helpers/shell-mocks'

const company = {
  name: 'Acme Corp',
  id: 'acme-corp',
  adminEmail: 'local-admin@acme.example',
}

function isCreation(request: Request) {
  return request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/tenants/'
}

async function startOnboarding(page: Page) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await page.route(url => url.pathname === '/api/v1/tenants/', route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: paged([]) })
    if (isCreation(route.request())) return route.fulfill({ status: 201, json: { id: company.id } })
    return route.fallback()
  })
  await mockJsonResponse(page, '**/api/v1/billing/plans**', [{
    key: 'free', name: 'Free', isTrial: true, isActive: true,
    interval: 'Monthly', currency: 'OMR', monthlyBasePrice: 0,
  }], { method: 'GET' })
  await mockJsonResponse(page, `**/api/v1/tenants/${company.id}/status`, {
    ...company, plan: 'free', isActive: true, expiryState: 'Active',
    validUpto: '2030-02-01T00:00:00Z', graceEndsUtc: '2030-02-08T00:00:00Z',
    hasConnectionString: false, issuer: company.id,
  })
  await mockJsonResponse(page, `**/api/v1/tenants/${company.id}/provisioning`, {
    tenantId: company.id, status: 'Completed', currentStep: 'CacheWarm', steps: [],
  })
  await mockJsonResponse(page, '**/api/v1/identity/impersonation/grants**', [])
  await mockJsonResponse(page, '**/api/v1/tenants/theme', { isDefault: true })

  await page.goto('/tenants')
  await page.getByRole('button', { name: 'New tenant', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'New tenant' })
  const field = (name: string) => dialog.getByLabel(name, { exact: true })
  return {
    dialog,
    displayName: field('Display name'),
    identifier: field('Identifier'),
    email: field('Admin email'),
    password: field('Initial admin password'),
    generate: dialog.getByRole('button', { name: 'Generate strong password' }),
    submit: dialog.getByRole('button', { name: 'Create tenant' }),
  }
}

test('the onboarding dialog reserves issuer and database settings for Advanced', async ({ page }) => {
  const { dialog, displayName, identifier, email, password, submit } = await startOnboarding(page)
  await expect(dialog.getByRole('heading', { name: 'New tenant' })).toBeVisible()
  await expect(displayName).toBeVisible()
  await expect(identifier).toBeVisible()
  await expect(email).toBeVisible()
  await expect(password).toBeVisible()
  await expect(submit).toBeVisible()
  const issuer = dialog.getByLabel('JWT issuer', { exact: true })
  await expect(issuer).toBeHidden()
  await dialog.getByRole('button', { name: /^Advanced/ }).click()
  await expect(issuer).toBeVisible()
  await expect(dialog.getByLabel('Connection string', { exact: true })).toBeVisible()
})

test('creation submits the derived identifier as issuer and the entered admin data', async ({ page }) => {
  const { displayName, identifier, email, password, generate, submit } = await startOnboarding(page)
  await displayName.fill(company.name)
  await expect(identifier).toHaveValue(company.id)
  await email.fill(company.adminEmail)
  await generate.click()
  const generated = await password.inputValue()
  const [request] = await Promise.all([page.waitForRequest(isCreation), submit.click()])
  const { name, id, issuer, adminEmail, adminPassword } = request.postDataJSON()
  expect({ name, id, issuer, adminEmail }).toEqual({ ...company, issuer: company.id })
  // Keep the local generated value out of assertion diagnostics.
  expect(adminPassword === generated).toBe(true)
})

test('manual editing can be reversed to resume automatic slug generation', async ({ page }) => {
  const { displayName, identifier, dialog } = await startOnboarding(page)
  await displayName.fill(company.name)
  await expect(identifier).toHaveValue(company.id)
  await expect(identifier).toHaveAttribute('readonly', '')
  await dialog.getByRole('button', { name: 'Edit', exact: true }).click()
  await expect(identifier).toBeEditable()
  await identifier.fill('acme-emea')
  await expect(identifier).toHaveValue('acme-emea')
  await dialog.getByRole('button', { name: 'Auto', exact: true }).click()
  await expect(identifier).toHaveValue(company.id)
  await expect(identifier).toHaveAttribute('readonly', '')
})

test('generating a password reveals at least twelve characters', async ({ page }) => {
  const { password, generate } = await startOnboarding(page)
  await expect(password).toBeVisible()
  await expect(password).toHaveAttribute('type', 'password')
  await generate.click()
  await expect(password).toHaveAttribute('type', 'text')
  await expect(password).toBeVisible()
  const length = await password.evaluate((input: HTMLInputElement) => input.value.length)
  expect(length).toBeGreaterThanOrEqual(12)
})

test('invalid slug and password both show feedback and prevent submission', async ({ page }) => {
  let posts = 0
  page.on('request', request => {
    if (isCreation(request)) posts++
  })
  const { dialog, displayName, identifier, email, password, submit } = await startOnboarding(page)
  await displayName.fill(company.name)
  await dialog.getByRole('button', { name: 'Edit', exact: true }).click()
  await identifier.fill('acme_bad')
  await email.fill(company.adminEmail)
  await password.fill('x')
  await submit.click()
  const alerts = dialog.getByRole('alert')
  await expect(alerts.filter({ hasText: 'Lowercase letters, digits, hyphens.' })).toBeVisible()
  await expect(alerts.filter({ hasText: 'At least 8 characters.' })).toBeVisible()
  expect(posts).toBe(0)
})
