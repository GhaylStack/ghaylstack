import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'

const forgotPassword = '**/api/v1/identity/forgot-password'

async function requestLink(page: Page, tenant: string) {
  const email = `recover-${randomUUID()}@example.test`
  await page.goto('/forgot-password')
  await page.getByLabel('Tenant', { exact: true }).fill(tenant)
  await page.getByLabel('Email', { exact: true }).fill(email)
  const [request] = await Promise.all([
    page.waitForRequest(forgotPassword),
    page.getByRole('button', { name: 'Send reset link' }).click(),
  ])
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toEqual({ email })
  expect(request.headers().tenant).toBe(tenant)
  return email
}

test('recovery explains the one-time link and labels both required inputs', async ({ page }) => {
  await page.goto('/forgot-password')
  await expect(page.getByRole('heading', { name: 'Reset your password' })).toBeVisible()
  await expect(page.getByLabel('Email', { exact: true })).toBeVisible()
  await expect(page.getByLabel('Tenant', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Send reset link', exact: true })).toBeVisible()
  await expect(page.getByText(/dispatch a one-time link/)).toBeVisible()
})

test('the root reset request carries the address in JSON and tenant in the header', async ({ page }) => {
  await mockJsonResponse(page, forgotPassword, JSON.stringify('Request accepted.'), { method: 'POST' })
  await requestLink(page, 'root')
  await expect(page.getByRole('heading', { name: 'Check your inbox' })).toBeVisible()
})

test('inbox instructions retain the selected tenant and address with a retry action', async ({ page }) => {
  const tenant = 'sandstone'
  await mockJsonResponse(page, forgotPassword, JSON.stringify('Request accepted.'), { method: 'POST' })
  const email = await requestLink(page, tenant)
  const status = page.getByRole('status')
  await expect(status.getByRole('heading', { name: 'Check your inbox' })).toBeVisible()
  await expect(status).toContainText(email)
  await expect(status).toContainText(`tenant ${tenant}`)
  await expect(status.getByRole('button', { name: 'Try a different address' })).toBeVisible()
})

test('a tenant resolution failure keeps the error in the form without inbox success', async ({ page }) => {
  const detail = 'Tenant was not found for this address.'
  await mockProblemDetails(page, forgotPassword, 500, { title: 'Tenant resolution failed', detail })
  await requestLink(page, 'missing-tenant')
  const alert = page.locator('form').getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await expect(page.getByRole('heading', { name: 'Check your inbox' })).toHaveCount(0)
})
