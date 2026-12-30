import { randomInt, randomUUID } from 'node:crypto'
import { expect, test, type Locator, type Page } from '@playwright/test'
import { mockJsonResponse, mockProblemDetails } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const identity = '**/api/v1/identity/'
const permissions = ['Permissions.Sessions.View', 'Permissions.Sessions.Revoke']

function session(isCurrentSession: boolean, ipAddress: string) {
  const now = Date.now()
  return {
    id: randomUUID(),
    isActive: true,
    isCurrentSession,
    ipAddress,
    userAgent: 'Synthetic browser',
    createdAt: new Date(now - 600_000).toISOString(),
    lastActivityAt: new Date(now - 60_000).toISOString(),
    expiresAt: new Date(now + 3_600_000).toISOString(),
  }
}

async function openSecurity(page: Page, enabled = false, sessions: ReturnType<typeof session>[] = []) {
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installShellMocks(page, permissions)
  await mockJsonResponse(page, identity + 'sessions/me', sessions, { method: 'GET' })
  await mockJsonResponse(page, identity + 'profile', {
    ...DEFAULT_PROFILE,
    twoFactorEnabled: enabled,
  }, { method: 'GET' })
  await page.goto('/settings/security')
  const factor = page.getByRole('region', { name: 'Two-factor authentication' })
  await expect(factor.getByText(enabled ? 'enabled' : 'disabled', { exact: true })).toBeVisible()
  return factor
}

async function openPasswordDialog(page: Page) {
  await openSecurity(page)
  await page.getByRole('button', { name: 'Change password' }).click()
  const dialog = page.getByRole('dialog', { name: 'Change password' })
  return {
    dialog,
    current: dialog.getByLabel('Current password', { exact: true }),
    replacement: dialog.getByLabel('New password', { exact: true }),
    confirmation: dialog.getByLabel('Confirm new password', { exact: true }),
    submit: dialog.getByRole('button', { name: 'Update password' }),
  }
}

// Assert field equality in memory without attaching generated values to diagnostics.
async function submitFields(page: Page, action: Locator, endpoint: string, fields: Record<string, string>) {
  const [request] = await Promise.all([page.waitForRequest(identity + endpoint), action.click()])
  expect(request.method()).toBe('POST')
  const body: Record<string, unknown> = request.postDataJSON()
  for (const [key, value] of Object.entries(fields)) {
    expect(body[key] === value, 'Submitted ' + key + ' must match its input').toBe(true)
  }
}

test('Change password focuses the current field under a level-two dialog heading', async ({ page }) => {
  const form = await openPasswordDialog(page)
  await expect(form.dialog.getByRole('heading', {
    name: 'Change password', exact: true, level: 2,
  })).toBeVisible()
  await expect(form.current).toBeFocused()
})

test('Password checks distinguish length, mismatched confirmation and reuse', async ({ page }) => {
  const form = await openPasswordDialog(page)
  let submissions = 0
  await page.route(identity + 'change-password', route => {
    submissions++
    return route.fulfill({ status: 400, json: { title: 'Unexpected submission' } })
  })
  const current = randomUUID()
  const next = randomUUID()
  await form.current.fill(current)
  await form.replacement.fill(next.slice(0, 7))
  await form.confirmation.fill(next.slice(0, 7))
  await expect(form.dialog.getByText('New password must be at least 8 characters.')).toBeVisible()
  await form.submit.click()
  const error = form.dialog.getByRole('alert')
  await expect(error).toContainText('New password must be at least 8 characters.')

  await form.replacement.fill(next.slice(0, 8))
  await form.confirmation.fill(randomUUID())
  await form.submit.click()
  await expect(error).toContainText("Passwords don't match.")

  await form.replacement.fill(current)
  await form.confirmation.fill(current)
  await form.submit.click()
  await expect(error).toContainText('New password must differ from the current one.')
  await expect(form.dialog).toBeVisible()
  expect(submissions).toBe(0)
})

test('A password change posts the three fields, closes the dialog and announces success', async ({ page }) => {
  const form = await openPasswordDialog(page)
  await mockJsonResponse(page, identity + 'change-password', '""', { method: 'POST' })
  const password = randomUUID()
  const newPassword = randomUUID()
  await form.current.fill(password)
  await form.replacement.fill(newPassword)
  await form.confirmation.fill(newPassword)
  await submitFields(page, form.submit, 'change-password', {
    password, newPassword, confirmNewPassword: newPassword,
  })
  await expect(page.getByText('Password changed', { exact: true })).toBeVisible()
  await expect(form.dialog).toHaveCount(0)
})

test('A rejected current password leaves the explanation inside the open dialog', async ({ page }) => {
  const form = await openPasswordDialog(page)
  const detail = 'Current password is incorrect.'
  await mockProblemDetails(page, identity + 'change-password', 400, { detail })
  const next = randomUUID()
  await form.current.fill(randomUUID())
  await form.replacement.fill(next)
  await form.confirmation.fill(next)
  await form.submit.click()
  await expect(form.dialog.getByRole('alert')).toBeVisible()
  await expect(form.dialog.getByRole('alert')).toContainText(detail)
  await expect(form.dialog).toBeVisible()
})

test('An unenrolled profile displays the disabled status and an enable action', async ({ page }) => {
  const factor = await openSecurity(page)
  await expect(factor.getByText('disabled', { exact: true })).toBeVisible()
  await expect(factor.getByRole('button', { name: 'Enable two-factor' })).toBeEnabled()
})

async function enroll(page: Page) {
  const factor = await openSecurity(page)
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
  const sharedKey = Array.from({ length: 24 }, () => alphabet.charAt(randomInt(alphabet.length))).join('')
  const authenticatorUri = 'otpauth://totp/Fixture?secret=' + sharedKey
  await mockJsonResponse(page, identity + '2fa/enroll', { sharedKey, authenticatorUri }, { method: 'POST' })
  const [request] = await Promise.all([
    page.waitForRequest(identity + '2fa/enroll'),
    factor.getByRole('button', { name: 'Enable two-factor' }).click(),
  ])
  expect(request.method()).toBe('POST')
  const dialog = page.getByRole('dialog', { name: 'Enable two-factor' })
  return {
    dialog,
    sharedKey,
    input: dialog.getByRole('textbox', { name: '6-digit code from your app' }),
    confirm: dialog.getByRole('button', { name: 'Confirm & enable' }),
  }
}

test('Setup presents an accessible QR image, the manual key and a six-digit input', async ({ page }) => {
  const setup = await enroll(page)
  const image = setup.dialog.getByRole('img', { name: 'Two-factor QR code' })
  await expect(image).toBeVisible()
  await expect.poll(() => image.evaluate(node => (node as HTMLImageElement).naturalWidth)).toBeGreaterThan(0)
  const key = setup.dialog.getByRole('code')
  await expect(key).toBeVisible()
  expect((await key.innerText()) === setup.sharedKey, 'Manual key must match enrollment').toBe(true)
  await expect(setup.input).toBeVisible()
})

async function changeFactor(page: Page, action: Locator, enabled: boolean, fields: Record<string, string>) {
  const path = enabled ? '2fa/verify' : '2fa/disable'
  let changed = false
  let refreshed = false
  // A read can only expose the new state once the corresponding POST has arrived.
  await page.route(identity + 'profile', route => {
    expect.soft(route.request().method()).toBe('GET')
    refreshed = changed
    return route.fulfill({ json: { ...DEFAULT_PROFILE, twoFactorEnabled: changed ? enabled : !enabled } })
  })
  await page.route(identity + path, route => {
    changed = true
    return route.fulfill({ status: 200, json: '' })
  })
  await submitFields(page, action, path, fields)
  const notice = enabled ? 'Two-factor enabled' : 'Two-factor disabled'
  await expect(page.getByText(notice, { exact: true })).toBeVisible()
  await expect.poll(() => refreshed).toBe(true)
  const factor = page.getByRole('region', { name: 'Two-factor authentication' })
  await expect(factor.getByText(enabled ? 'enabled' : 'disabled', { exact: true })).toBeVisible()
}

test('Confirm sends the six digits and refreshes the enabled profile', async ({ page }) => {
  const setup = await enroll(page)
  const code = String(randomInt(100000, 1000000))
  await setup.input.fill(code)
  await changeFactor(page, setup.confirm, true, { code })
})

test('Confirmation is disabled until the sixth character is present', async ({ page }) => {
  const setup = await enroll(page)
  const code = String(randomInt(100000, 1000000))
  await expect(setup.confirm).toBeDisabled()
  await setup.input.fill(code.slice(0, 5))
  await expect(setup.confirm).toBeDisabled()
  await setup.input.fill(code)
  await expect(setup.confirm).toBeEnabled()
})

test('Enrolled users have a password field and a disable action', async ({ page }) => {
  const factor = await openSecurity(page, true)
  await expect(factor.getByLabel('Current password', { exact: true })).toBeVisible()
  await expect(factor.getByRole('button', { name: 'Disable two-factor' })).toBeVisible()
})

test('Disabling posts the current password and refreshes the unenrolled profile', async ({ page }) => {
  const factor = await openSecurity(page, true)
  const currentPassword = randomUUID()
  await factor.getByLabel('Current password', { exact: true }).fill(currentPassword)
  const disable = factor.getByRole('button', { name: 'Disable two-factor' })
  await changeFactor(page, disable, false, { currentPassword })
})

for (const known of [false, true]) {
  const state = known ? 'identified' : 'unidentified'
  test('Session controls with an ' + state + ' current device', async ({ page }) => {
    const local = session(known, '192.0.2.10')
    const other = session(false, '192.0.2.20')
    await openSecurity(page, false, [other, local])
    const region = page.getByRole('region', { name: 'Active sessions' })
    const revoke = region.getByRole('button', { name: 'Revoke', exact: true })
    await expect(revoke).toHaveCount(known ? 1 : 2)
    await expect(revoke.first()).toBeVisible()
    const bulk = region.getByRole('button', { name: 'Sign out everywhere else' })
    if (!known) {
      await expect(bulk).toBeDisabled()
      return
    }

    const requests: unknown[] = []
    await page.route(identity + 'sessions/revoke-all', route => {
      expect.soft(route.request().method()).toBe('POST')
      requests.push(route.request().postDataJSON())
      return route.fulfill({ json: 1 })
    })
    await bulk.click()
    const dialog = page.getByRole('dialog', { name: 'Sign out everywhere else' })
    await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused()
    expect(requests).toHaveLength(0)
    await dialog.getByRole('button', { name: 'Sign out everywhere else' }).click()
    await expect(dialog).toHaveCount(0)
    expect(requests).toEqual([{ exceptSessionId: local.id }])
  })
}
