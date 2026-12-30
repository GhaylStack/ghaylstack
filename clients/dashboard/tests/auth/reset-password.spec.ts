import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { installShellMocks } from '../helpers/shell-mocks'

const reset = '**/api/v1/identity/reset-password'

async function openReset(page: Page) {
  const email = 'change+' + randomUUID() + '@example.test'
  const token = 'reset+/' + randomUUID() + '='
  const tenant = 'acme'
  const query = new URLSearchParams({ email, token, tenant })
  const url = '/reset-password?' + query
  await page.goto(url)
  return {
    url,
    email,
    tenant,
    token,
    password: 'Tq7!' + randomUUID(),
    first: page.getByLabel('New password', { exact: true }),
    second: page.getByLabel('Confirm password', { exact: true }),
    submit: page.getByRole('button', { name: 'Set new password', exact: true }),
  }
}

async function enterMatchingPair(form: Awaited<ReturnType<typeof openReset>>) {
  await form.first.fill(form.password)
  await form.second.fill(form.password)
}

test.beforeEach(async ({ page }) => {
  await installShellMocks(page)
})

test('an incomplete link offers another reset request', async ({ page }) => {
  await page.goto('/reset-password')
  await expect(page.getByRole('heading', { name: 'This link is incomplete' })).toBeVisible()
  const request = page.getByRole('link', { name: 'Request a new link' })
  await expect(request).toBeVisible()
  await expect(request).toHaveAttribute('href', '/forgot-password')
})

test('the reset form identifies the address and tenant from the link', async ({ page }) => {
  const { email, tenant, first, second } = await openReset(page)
  await expect(page.getByRole('heading', { name: 'Set a new password' })).toBeVisible()
  await expect(page.getByText('Resetting password for ' + email + ' on ' + tenant + '.')).toBeVisible()
  await expect(first).toBeVisible()
  await expect(second).toBeVisible()
})

test('the strength indicator updates as length and character classes change', async ({ page }) => {
  const { first, password } = await openReset(page)
  await first.fill(randomUUID().slice(0, 3))
  await expect(page.getByText('Weak', { exact: true })).toBeVisible()
  await first.fill('Tq7' + randomUUID().slice(0, 5))
  await expect(page.getByText('Fair', { exact: true })).toBeVisible()
  await first.fill(password)
  await expect(page.getByText('Strong', { exact: true })).toBeVisible()
})

test('matching strong entries enable the initially disabled submit action', async ({ page }) => {
  const form = await openReset(page)
  await expect(form.submit).toBeDisabled()
  await enterMatchingPair(form)
  await expect(form.submit).toBeEnabled()
})

test('the reset posts the link data and new password before returning to login', async ({ page }) => {
  await mockJsonResponse(page, reset, '""', { method: 'POST' })
  const form = await openReset(page)
  await enterMatchingPair(form)
  const [request] = await Promise.all([page.waitForRequest(reset), form.submit.click()])
  expect(request.method()).toBe('POST')
  expect(request.headers().tenant).toBe(form.tenant)
  expect(request.postDataJSON()).toMatchObject({
    email: form.email,
    password: form.password,
    token: form.token,
  })
  await expect(page).toHaveURL('/login')
})

test('an expired link keeps the reset URL and reports expiry inline', async ({ page }) => {
  const detail = 'Your reset link has expired. Request another link.'
  await mockProblemDetails(page, reset, 400, { detail })
  const form = await openReset(page)
  await enterMatchingPair(form)
  await form.submit.click()
  const alert = page.getByRole('main').getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await expect(page).toHaveURL(form.url)
})

test('correcting a mismatch replaces the warning with positive confirmation', async ({ page }) => {
  const { first, second, password } = await openReset(page)
  const mismatch = page.getByText("Doesn't match yet", { exact: true })
  const match = page.getByText('Passwords match', { exact: true })
  await first.fill(password)
  await second.fill(password.slice(0, -1))
  await expect(mismatch).toBeVisible()
  await expect(match).toBeHidden()
  await second.fill(password)
  await expect(mismatch).toBeHidden()
  await expect(match).toBeVisible()
})

test('editing a rejected password dismisses the stale server error', async ({ page }) => {
  const detail = 'Choose a password you have not used recently.'
  await mockProblemDetails(page, reset, 400, { detail })
  const form = await openReset(page)
  await enterMatchingPair(form)
  await form.submit.click()
  const alert = page.getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await form.first.fill(form.password + 'x')
  await expect(alert).toBeHidden()
  await expect(page.getByText(detail)).toBeHidden()
})
