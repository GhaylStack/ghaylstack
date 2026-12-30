import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'

const confirmation = '**/api/v1/identity/confirm-email**'

async function followEmailLink(page: Page) {
  const fields = { userId: randomUUID(), code: `link+${randomUUID()}/=`, tenant: 'root' }
  const [request] = await Promise.all([
    page.waitForRequest(confirmation),
    page.goto(`/confirm-email?${new URLSearchParams(fields)}`),
  ])
  const url = new URL(request.url())
  expect(request.method()).toBe('GET')
  expect(url.pathname).toBe('/api/v1/identity/confirm-email')
  expect(Object.fromEntries(url.searchParams)).toEqual(fields)
  expect(request.headers().tenant).toBe(fields.tenant)
}

test('a link without its parameters explains why confirmation failed', async ({ page }) => {
  const requests: string[] = []
  await page.route(confirmation, route => {
    requests.push(route.request().method())
    return route.abort()
  })
  await page.goto('/confirm-email')
  await expect(page.getByRole('heading', { name: "Couldn't confirm your email" })).toBeVisible()
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText('missing required parameters')
  expect(requests).toHaveLength(0)
})

test('opening an accepted link confirms the address and offers sign-in', async ({ page }) => {
  const message = 'Your email address has been confirmed.'
  await mockJsonResponse(page, confirmation, JSON.stringify(message), { method: 'GET' })
  await followEmailLink(page)
  const status = page.getByRole('status')
  await expect(status.getByRole('heading', { name: 'Email confirmed' })).toBeVisible()
  await expect(status.getByText(message, { exact: true })).toBeVisible()
  const next = status.getByRole('link', { name: 'Continue to sign in', exact: true })
  await expect(next).toBeVisible()
  await expect(next).toHaveAttribute('href', '/login')
  await next.click()
  await expect(page).toHaveURL('/login')
})

test('a rejected link shows the problem and both recovery paths', async ({ page }) => {
  const detail = 'This email confirmation link is invalid.'
  await mockProblemDetails(page, confirmation, 400, { detail })
  await followEmailLink(page)
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  const back = page.getByRole('link', { name: 'Back to sign in', exact: true })
  const reset = page.getByRole('link', { name: 'Reset password instead', exact: true })
  await expect(back).toBeVisible()
  await expect(back).toHaveAttribute('href', '/login')
  await expect(reset).toBeVisible()
  await expect(reset).toHaveAttribute('href', '/forgot-password')
})
