import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { installShellMocks } from '../helpers/shell-mocks'

const confirmation = '**/api/v1/identity/confirm-email**'
const message = 'Your email address has been confirmed.'

async function openLink(page: Page) {
  const values = { userId: randomUUID(), code: 'verify+/' + randomUUID() + '=', tenant: 'acme' }
  const [request] = await Promise.all([
    page.waitForRequest(confirmation),
    page.goto('/confirm-email?' + new URLSearchParams(values)),
  ])

  expect(request.method()).toBe('GET')
  const url = new URL(request.url())
  expect(url.pathname).toBe('/api/v1/identity/confirm-email')
  expect(Object.fromEntries(url.searchParams)).toEqual(values)
  expect(request.headers().tenant).toBe(values.tenant)
}

function continuation(page: Page) {
  return page.getByRole('link', { name: 'Continue to sign in', exact: true })
}

test.beforeEach(async ({ page }) => {
  await installShellMocks(page)
})

test('a bare confirmation URL explains that required parameters are missing', async ({ page }) => {
  await page.goto('/confirm-email')
  await expect(page.getByRole('heading', { name: "Couldn't confirm your email" })).toBeVisible()
  await expect(page.getByRole('alert')).toContainText('This confirmation link is missing required parameters.')
})

test('opening the email link immediately confirms it and offers sign-in', async ({ page }) => {
  await mockJsonResponse(page, confirmation, JSON.stringify(message), { method: 'GET' })
  await openLink(page)
  await expect(page.getByRole('heading', { name: 'Email confirmed', exact: true })).toBeVisible()
  const status = page.getByRole('main').getByRole('status')
  await expect(status).toBeVisible()
  await expect(status).toHaveText(message)
  await expect(continuation(page)).toBeVisible()
  await expect(continuation(page)).toHaveAttribute('href', '/login')
})

test('an invalid confirmation offers sign-in and password recovery', async ({ page }) => {
  const detail = 'This confirmation link is invalid.'
  await mockProblemDetails(page, confirmation, 400, { detail })
  await openLink(page)
  await expect(page.getByRole('heading', { name: "Couldn't confirm your email" })).toBeVisible()
  await expect(page.getByRole('alert')).toContainText(detail)
  const back = page.getByRole('link', { name: 'Back to sign in', exact: true })
  const reset = page.getByRole('link', { name: 'Reset password instead', exact: true })
  await expect(back).toBeVisible()
  await expect(back).toHaveAttribute('href', '/login')
  await expect(reset).toBeVisible()
  await expect(reset).toHaveAttribute('href', '/forgot-password')
})

test('the continuation takes the confirmed user to the sign-in form', async ({ page }) => {
  await mockJsonResponse(page, confirmation, JSON.stringify(message), { method: 'GET' })
  await openLink(page)
  await continuation(page).click()
  await expect(page).toHaveURL('/login')
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible()
})
