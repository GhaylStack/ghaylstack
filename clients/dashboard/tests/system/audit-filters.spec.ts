import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const path = '/api/v1/audits'
const first = {
  id: '4692c202-edbf-46ca-9bcb-2204621644db',
  source: 'api.identity.BeginReview', eventType: 'Security', severity: 'Warning', tags: 65,
  occurredAtUtc: '2026-03-12T10:30:00Z', correlationId: 'review-24', traceId: 'trace-1',
}
const second = {
  ...first, id: '4692c202-edbf-46ca-9bcb-2204621644dc',
  source: 'api.identity.FinishReview', occurredAtUtc: '2026-03-12T10:31:00Z', traceId: 'trace-2',
}

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.AuditTrails.View'])
  await page.route(url => url.pathname === path, route =>
    route.fulfill({ json: paged([first], { pageSize: 25 }) }))
  await mockJsonResponse(page, `**${path}/summary*`, {
    eventsBySeverity: { Warning: 1 }, eventsBySource: { [first.source]: 1 },
    eventsByType: { Security: 1 }, eventsByTenant: { [TEST_USER.tenant]: 1 },
  })
  await page.goto('/system/audits')
  await expect(page.getByRole('button', { name: first.source })).toBeVisible()
})

function nextQuery(page: Page, endpoint = path) {
  return page.waitForRequest(request =>
    request.method() === 'GET' && new URL(request.url()).pathname === endpoint,
  ).then(request => new URL(request.url()).searchParams)
}

function fields(query: URLSearchParams) {
  const result: Record<string, string> = {}
  query.forEach((value, name) => { result[name] = value })
  return result
}

test('audit dates bound both requests while type and tag filters apply only to the list', async ({ page }) => {
  await page.getByText('Advanced', { exact: true }).click()
  const [hidden] = await Promise.all([
    nextQuery(page), page.getByRole('checkbox', { name: 'Hide system activity' }).check(),
  ])
  expect(hidden.get('ExcludeEventType')).toBe('Activity')
  const [security] = await Promise.all([
    nextQuery(page), page.getByRole('button', { name: 'Security', exact: true }).click(),
  ])
  expect(security.get('EventType')).toBe('Security')
  expect(security.has('ExcludeEventType')).toBe(false)
  await expect(page.getByRole('checkbox', { name: 'Hide system activity' })).not.toBeChecked()
  for (const name of ['PII masked', 'Authz']) {
    await Promise.all([nextQuery(page), page.getByRole('checkbox', { name, exact: true }).check()])
  }
  await Promise.all([
    nextQuery(page), nextQuery(page, path + '/summary'),
    page.getByLabel('From', { exact: true }).fill('2026-03-10'),
  ])
  const [list, summary] = await Promise.all([
    nextQuery(page), nextQuery(page, path + '/summary'),
    page.getByLabel('Through', { exact: true }).fill('2026-03-12'),
  ])
  const dates = { FromUtc: '2026-03-10T00:00:00.000Z', ToUtc: '2026-03-12T23:59:59.999Z' }
  expect(fields(summary)).toEqual(dates)
  expect(fields(list)).toEqual({
    ...dates, EventType: 'Security', Tags: '65', PageNumber: '1', PageSize: '25',
  })
})

test('following a related event changes which trace is applied and keeps the existing severity', async ({ page }) => {
  for (const entry of [first, second]) {
    await mockJsonResponse(page, `**${path}/${entry.id}`, {
      ...entry, receivedAtUtc: entry.occurredAtUtc, payload: { step: entry.source },
    })
  }
  await mockJsonResponse(page, `**${path}/by-correlation/${first.correlationId}`, [first, second])
  await Promise.all([
    nextQuery(page), page.getByRole('combobox', { name: 'Severity' }).selectOption('Warning'),
  ])
  await page.getByRole('button', { name: first.source }).click()
  const drawer = page.getByRole('dialog', { name: 'Audit detail' })
  await expect(drawer.getByRole('button', { name: /Begin Review/ })).toBeDisabled()
  await drawer.getByRole('button', { name: /Finish Review/ }).click()
  await expect(drawer.getByRole('heading', { name: 'Finish Review' })).toBeVisible()
  await expect(drawer.getByRole('button', { name: /Finish Review/ })).toBeDisabled()
  const [query] = await Promise.all([
    nextQuery(page), drawer.getByRole('button', { name: 'All by trace' }).click(),
  ])
  await expect(drawer).toBeHidden()
  expect(query.get('TraceId')).toBe(second.traceId)
  expect(query.get('Severity')).toBe('Warning')
  expect(query.has('CorrelationId')).toBe(false)
})
