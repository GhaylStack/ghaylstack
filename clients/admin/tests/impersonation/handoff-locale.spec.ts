import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { fakeJwt, seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

test.use({ locale: 'en-US' })

const languages = {
  'ar-OM': {
    item: 'العربية (عُمان)', direction: 'rtl', reopen: 'إعادة فتح', reason: /^السبب\s/,
    duration: '15 دقائق', start: 'بدء انتحال شخصية لمدة 15 دقيقة',
  },
  'en-US': {
    item: 'English (US)', direction: 'ltr', reopen: 'Re-open', reason: /^Reason\s/,
    duration: '15 minutes', start: 'Start 15-min impersonation',
  },
}
const permissions = ['Permissions.Impersonation.View', 'Permissions.Users.Impersonate']
const parties = {
  actorUserId: TEST_USER.sub,
  actorTenantId: TEST_USER.tenant,
  impersonatedUserId: 'local-violet',
  impersonatedTenantId: 'acme',
}
const subject = 'violet@example.test'
const startPath = '/api/v1/identity/impersonation/start'

async function prepareOperator(page: Page) {
  await page.route('**/api/v1/**', route => {
    const request = route.request()
    throw new Error(`Unexpected API call: ${request.method()} ${new URL(request.url()).pathname}`)
  })
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  const now = Date.now()
  const grant = {
    ...parties,
    id: 'violet-review',
    actorUserName: TEST_USER.email,
    impersonatedUserName: subject,
    reason: 'Inspect the member workspace',
    status: 'Active',
    startedAtUtc: new Date(now - 120_000).toISOString(),
    expiresAtUtc: new Date(now + 300_000).toISOString(),
  }
  await mockJsonResponse(page, '**/api/v1/identity/impersonation/grants**', [grant], { method: 'GET' })

  // Changing the language from the menu can renew the operator's local session.
  const iat = Math.floor(now / 1000)
  await mockJsonResponse(page, '**/api/v1/identity/token/refresh', {
    token: fakeJwt({
      sub: TEST_USER.sub, tenant: TEST_USER.tenant, email: TEST_USER.email,
      given_name: TEST_USER.firstName, family_name: TEST_USER.lastName,
      name: `${TEST_USER.firstName} ${TEST_USER.lastName}`, permissions, iat, exp: iat + 3600,
    }),
    refreshToken: 'local-operator-marker',
    refreshTokenExpiryTime: new Date(now + 86_400_000).toISOString(),
  }, { method: 'POST' })

  const started = {
    ...parties,
    accessToken: 'opaque-local-violet-marker',
    accessTokenExpiresAt: new Date(now + 900_000).toISOString(),
  }
  await mockJsonResponse(page, `**${startPath}`, started, { method: 'POST' })
  return started
}

type RecordedWindow = typeof window & { openedForTest: string[] }

async function checkHandoff(page: Page, culture: keyof typeof languages) {
  const labels = languages[culture]
  const started = await prepareOperator(page)
  // Record the actual browser call without opening a dashboard or contacting its origin.
  await page.addInitScript(() => {
    const recorded = window as RecordedWindow
    recorded.openedForTest = []
    window.open = url => {
      recorded.openedForTest.push(String(url))
      return null
    }
  })
  await page.goto('/impersonation')
  const html = page.locator('html')
  const row = page.getByRole('article').filter({ has: page.getByText(subject, { exact: true }) })
  await expect(row.getByText(subject, { exact: true })).toBeVisible()
  await expect(html).toHaveAttribute('lang', 'en-US')
  await page.getByRole('button', { name: 'Language', exact: true }).click()
  const select = page.getByRole('menuitem', { name: labels.item, exact: true })
  if (culture === 'ar-OM') {
    // Let the language change finish refreshing the shell before opening the dialog.
    const [refresh] = await Promise.all([
      page.waitForResponse('**/api/v1/identity/token/refresh'),
      select.click(),
    ])
    await refresh.finished()
  } else {
    await select.click()
  }
  await expect(html).toHaveAttribute('lang', culture)
  await expect(html).toHaveAttribute('dir', labels.direction)
  await row.getByRole('button', { name: labels.reopen, exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText(subject, { exact: true })).toBeVisible()
  const reason = 'Check the tenant navigation with the selected locale'
  await dialog.getByRole('textbox', { name: labels.reason }).fill(reason)
  await expect(dialog.getByRole('radio', { name: labels.duration, exact: true })).toBeChecked()
  const [request] = await Promise.all([
    page.waitForRequest(request => request.method() === 'POST' && new URL(request.url()).pathname === startPath),
    dialog.getByRole('button', { name: labels.start, exact: true }).click(),
  ])
  expect(request.headers().tenant).toBe(TEST_USER.tenant)
  expect(request.postDataJSON()).toMatchObject({
    targetUserId: parties.impersonatedUserId,
    targetTenantId: parties.impersonatedTenantId,
    durationMinutes: 15,
    reason,
  })
  await expect(dialog).toBeHidden()
  const opened = await page.evaluate(() => (window as RecordedWindow).openedForTest)
  expect(opened).toHaveLength(1)
  const handoff = new URL(opened[0])
  expect(handoff.search).toBe('')
  const marker = '#impersonate?'
  expect(handoff.hash.startsWith(marker)).toBe(true)
  const fields = new URLSearchParams(handoff.hash.slice(marker.length))
  expect(fields.getAll('locale')).toEqual([culture])
  expect(fields.getAll('token')).toEqual([started.accessToken])
  expect(fields.getAll('tenant')).toEqual([started.impersonatedTenantId])
  expect(fields.getAll('expiresAt')).toEqual([started.accessTokenExpiresAt])
}

test('an Arabic operator reopens the subject in ar-OM from an English default', async ({ page }) => {
  await checkHandoff(page, 'ar-OM')
})

test('an English operator reopens the subject in en-US', async ({ page }) => {
  await checkHandoff(page, 'en-US')
})
