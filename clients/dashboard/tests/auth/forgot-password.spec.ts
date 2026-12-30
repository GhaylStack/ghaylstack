import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { installShellMocks } from '../helpers/shell-mocks'

const endpoint = '**/api/v1/identity/forgot-password'

async function askForLink(page: Page, tenant: string) {
  const email = 'recovery+' + randomUUID() + '@example.test'
  await page.getByLabel('Tenant').fill(tenant)
  await page.getByLabel('Email').fill(email)
  const [request] = await Promise.all([
    page.waitForRequest(endpoint),
    page.getByRole('button', { name: 'Send reset link' }).click(),
  ])
  expect(request.method()).toBe('POST')
  expect(request.headers().tenant).toBe(tenant)
  expect(request.postDataJSON()).toMatchObject({ email })
  return email
}

test.beforeEach(async ({ page }) => {
  await installShellMocks(page)
  await page.goto('/forgot-password')
})

test('the reset request identifies the tenant and email fields', async ({ page }) => {
  await expect(page.getByRole('heading', { name: 'Reset your password' })).toBeVisible()
  await expect(page.getByLabel('Email', { exact: true })).toBeVisible()
  await expect(page.getByLabel('Tenant', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Send reset link' })).toBeVisible()
})

test('requesting a link posts the entered address with the Acme tenant header', async ({ page }) => {
  await mockJsonResponse(page, endpoint, '""', { method: 'POST' })
  await askForLink(page, 'acme')
})

test('the inbox guidance uses the selected tenant and offers a retry', async ({ page }) => {
  await mockJsonResponse(page, endpoint, '""', { method: 'POST' })
  const email = await askForLink(page, 'globex')
  const inbox = page.getByRole('status')
  await expect(inbox.getByRole('heading', { name: 'Check your inbox' })).toBeVisible()
  await expect(inbox).toContainText(email)
  await expect(inbox).toContainText('tenant globex')
  await expect(inbox.getByRole('button', { name: 'Try a different address' })).toBeVisible()
})

test('an unresolved tenant displays the problem and keeps the inbox guidance hidden', async ({ page }) => {
  const detail = 'Tenant northwind could not be found.'
  await mockProblemDetails(page, endpoint, 500, { detail })
  await askForLink(page, 'northwind')
  const alert = page.getByRole('main').getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await expect(page.getByRole('heading', { name: 'Check your inbox' })).toHaveCount(0)
})
