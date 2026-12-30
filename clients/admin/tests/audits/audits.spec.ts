import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks, paged } from '../helpers/shell-mocks'

const login = {
  id: 'db2c96ae-665a-45b8-be11-b64f3a5496b1',
  source: 'Harbor sign-in',
  correlationId: 'dock-514',
  tenantId: TEST_USER.tenant,
  userId: TEST_USER.sub,
  severity: 'Information',
  eventType: 'Security',
  receivedAtUtc: '2026-08-01T08:00:05Z',
  occurredAtUtc: '2026-08-01T08:00:00Z',
}

async function viewAuditTrail(page: Page, events: typeof login[]) {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  const api = '**/api/v1/audits'
  await mockJsonResponse(page, api + '/?*', paged(events, { pageSize: 25 }), { method: 'GET' })
  function countBy(field: keyof typeof login) {
    const counts: Record<string, number> = {}
    for (const event of events) {
      const key = event[field]
      counts[key] = (counts[key] ?? 0) + 1
    }
    return counts
  }
  const summary = {
    eventsByType: countBy('eventType'),
    eventsBySeverity: countBy('severity'),
    eventsBySource: countBy('source'),
    eventsByTenant: countBy('tenantId'),
  }
  await mockJsonResponse(page, api + '/summary*', summary, { method: 'GET' })
  const details = { ...login, payload: JSON.stringify({ action: 'login' }) }
  await mockJsonResponse(page, api + '/' + login.id, details, { method: 'GET' })
  await page.goto('/audits')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Audit trail', exact: true })).toBeVisible()
  return main
}

test('The audit summary accompanies the source and correlation preview', async ({ page }) => {
  const main = await viewAuditTrail(page, [login])
  for (const label of ['Total events', 'Errors + critical', 'Security events', 'Exceptions']) {
    await expect(main.getByText(label, { exact: true })).toBeVisible()
  }
  for (const label of ['Total events', 'Security events']) {
    const card = main.locator('.stat').filter({ has: page.getByText(label, { exact: true }) })
    await expect(card.getByText('1', { exact: true })).toBeVisible()
  }
  const record = main.getByRole('row').filter({ hasText: login.source })
  await expect(record.getByRole('button', { name: login.source, exact: true })).toBeVisible()
  const preview = 'corr · ' + login.correlationId
  await expect(record.getByText(preview, { exact: true })).toBeVisible()
})

test('Empty audit results explain that no events match the filters', async ({ page }) => {
  const main = await viewAuditTrail(page, [])
  const name = 'No audit events match your filters.'
  await expect(main.getByRole('heading', { name, exact: true })).toBeVisible()
})

test('Audit filters start at all types and severities and offer a scoped search', async ({ page }) => {
  const main = await viewAuditTrail(page, [login])
  const filters = main.getByRole('group', { name: 'Filters', exact: true })
  await expect(filters).toBeVisible()
  await expect(filters.getByRole('button', { name: 'All event types', exact: true })).toBeVisible()
  await expect(filters.getByRole('button', { name: 'All severities', exact: true })).toBeVisible()
  const search = filters.getByRole('searchbox')
  await expect(search).toBeVisible()
  await expect(search).toHaveAttribute('placeholder', /user.*source.*correlation/i)
})

test('Selecting a source opens the matching login event with its payload', async ({ page }) => {
  const main = await viewAuditTrail(page, [login])
  await main.getByRole('button', { name: login.source, exact: true }).click()
  const details = page.getByRole('dialog', { name: 'Security event', exact: true })
  await expect(details).toBeVisible()
  await expect(details.getByText('Correlation id', { exact: true })).toBeVisible()
  await expect(details.getByText(login.correlationId, { exact: true })).toBeVisible()
  await expect(details.getByText(/"action"\s*:\s*"login"/)).toBeVisible()
})
