import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installAdminShellMocks } from '../helpers/shell-mocks'

const permissions = ['Permissions.Impersonation.View', 'Permissions.Impersonation.Revoke']
const activeAddress = 'hazel@example.test'

function grants() {
  const now = Date.now()
  const minutes = (offset: number) => new Date(now + offset * 60_000).toISOString()
  const grant = (status: string, address: string, start: number) => ({
    id: `grant-${status}`,
    actorUserId: TEST_USER.sub,
    actorUserName: TEST_USER.email,
    actorTenantId: TEST_USER.tenant,
    impersonatedUserId: `member-${status}`,
    impersonatedUserName: address,
    impersonatedTenantId: 'acme',
    reason: 'Verify the member overview',
    startedAtUtc: minutes(start),
    expiresAtUtc: minutes(start + 15),
    status,
  })
  return [
    grant('Active', activeAddress, -2),
    { ...grant('Ended', 'birch@example.test', -6), endedAtUtc: minutes(-4) },
    {
      ...grant('Revoked', 'juniper@example.test', -10),
      revokedAtUtc: minutes(-7), revokedBy: TEST_USER.sub, revokeReason: 'Operator review',
    },
    grant('Expired', 'cedar@example.test', -25),
  ]
}

async function openGrants(page: Page, records = grants()) {
  await page.route('**/api/v1/**', route => {
    const request = route.request()
    throw new Error(`Unexpected API call: ${request.method()} ${new URL(request.url()).pathname}`)
  })
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installAdminShellMocks(page, permissions)
  await page.route('**/api/v1/identity/impersonation/grants**', route => {
    const request = route.request()
    expect(request.method()).toBe('GET')
    expect(request.headers().tenant).toBe(TEST_USER.tenant)
    const status = new URL(request.url()).searchParams.get('Status')
    const json = status ? records.filter(record => record.status === status) : records
    return route.fulfill({ json })
  })
  await page.goto('/impersonation')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Impersonation', level: 1, exact: true })).toBeVisible()
  return main
}

test('the grant overview explains each outcome and identifies its subject', async ({ page }) => {
  const records = grants()
  const main = await openGrants(page, records)
  await expect(main.getByRole('article').getByText(activeAddress, { exact: true })).toBeVisible()
  await main.getByRole('combobox', { name: 'All statuses' }).selectOption({ label: 'All statuses' })
  await expect(main.getByRole('article')).toHaveCount(4)
  for (const caption of ['in-flight tokens', 'operator clicked End', 'forcibly invalidated', 'reached natural TTL']) {
    await expect(main.getByText(caption, { exact: true })).toBeVisible()
  }
  for (const record of records) {
    const subject = page.getByText(record.impersonatedUserName, { exact: true })
    const row = main.getByRole('article').filter({ has: subject })
    await expect(row.getByText(record.status, { exact: true })).toBeVisible()
    if (record.status !== 'Active') await expect(row.getByRole('button', { name: 'Revoke' })).toHaveCount(0)
  }
})

test('historical grants alone leave the active list empty', async ({ page }) => {
  const history = grants().filter(record => record.status !== 'Active')
  const main = await openGrants(page, history)
  await expect(main.getByRole('heading', { name: 'No active impersonations.', exact: true })).toBeVisible()
  await expect(main.getByRole('article')).toHaveCount(0)
})

test('the active subject’s own card offers Revoke', async ({ page }) => {
  const main = await openGrants(page)
  const row = main.getByRole('article').filter({ has: page.getByText(activeAddress, { exact: true }) })
  await expect(row).toBeVisible()
  await expect(row.getByText('Active', { exact: true })).toBeVisible()
  await expect(row.getByRole('button', { name: 'Revoke', exact: true })).toBeVisible()
})
