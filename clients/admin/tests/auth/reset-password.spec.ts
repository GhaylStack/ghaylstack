import { randomInt, randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'

const reset = '**/api/v1/identity/reset-password'

async function openReset(page: Page) {
  const link = {
    email: `reset+${randomUUID()}@example.test`,
    token: `test+${randomUUID()}/=`,
    tenant: 'root',
  }
  const path = `/reset-password?${new URLSearchParams(link)}`
  await page.goto(path)
  return {
    ...link,
    path,
    password: `Ea9!${randomUUID()}`,
    first: page.getByLabel('New password', { exact: true }),
    confirmation: page.getByLabel('Confirm password', { exact: true }),
    submit: page.getByRole('button', { name: 'Set new password', exact: true }),
  }
}

async function submitPair(page: Page) {
  const form = await openReset(page)
  await form.first.fill(form.password)
  await form.confirmation.fill(form.password)
  const [request] = await Promise.all([page.waitForRequest(reset), form.submit.click()])
  expect(request.method()).toBe('POST')
  expect(request.headers().tenant).toBe(form.tenant)
  expect(request.postDataJSON()).toMatchObject({
    email: form.email,
    password: form.password,
    token: form.token,
  })
  return form.path
}

test('an incomplete reset link directs the operator to request a replacement', async ({ page }) => {
  await page.goto('/reset-password')
  await expect(page.getByRole('heading', { name: 'This link is incomplete' })).toBeVisible()
  const replacement = page.getByRole('link', { name: 'Request a new link' })
  await expect(replacement).toBeVisible()
  await expect(replacement).toHaveAttribute('href', '/forgot-password')
})

test('the form identifies the recipient and tenant above both password fields', async ({ page }) => {
  const form = await openReset(page)
  await expect(page.getByRole('heading', { name: 'Set a new password' })).toBeVisible()
  await expect(page.getByText(`Resetting password for ${form.email} on ${form.tenant}.`)).toBeVisible()
  await expect(form.first).toBeVisible()
  await expect(form.confirmation).toBeVisible()
})

test('the indicator distinguishes weak, fair and strong inputs', async ({ page }) => {
  const form = await openReset(page)
  await form.first.fill(randomUUID().slice(0, 3))
  await expect(page.getByText('Weak', { exact: true })).toBeVisible()
  await form.first.fill(`Fa${randomInt(100000, 1000000)}`)
  await expect(page.getByText('Fair', { exact: true })).toBeVisible()
  await form.first.fill(form.password)
  await expect(page.getByText('Strong', { exact: true })).toBeVisible()
})

test('submission is enabled only after the new password is confirmed', async ({ page }) => {
  const form = await openReset(page)
  await expect(form.submit).toBeDisabled()
  await form.first.fill(form.password)
  await form.confirmation.fill(form.password + 'x')
  await expect(form.submit).toBeDisabled()
  await form.confirmation.fill(form.password)
  await expect(form.submit).toBeEnabled()
})

test('the root reset posts the original token and returns to sign-in', async ({ page }) => {
  await mockJsonResponse(page, reset, JSON.stringify('Password changed.'), { method: 'POST' })
  await submitPair(page)
  await expect(page).toHaveURL('/login')
})

test('an expired token leaves the reset form open with the expiry detail', async ({ page }) => {
  const detail = 'This password reset link has expired.'
  await mockProblemDetails(page, reset, 400, { detail })
  const path = await submitPair(page)
  const alert = page.locator('form').getByRole('alert')
  await expect(alert).toBeVisible()
  await expect(alert).toContainText(detail)
  await expect(page).toHaveURL(path)
})
