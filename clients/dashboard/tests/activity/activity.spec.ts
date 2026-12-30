import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

async function openActivity(page: Page, { canRead = true, online = true } = {}) {
  const permissions = canRead ? ['Permissions.AuditTrails.View'] : []
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installShellMocks(page, permissions)

  const auditReads: URLSearchParams[] = []
  const catalogChange = {
    id: 'catalog-revision-17',
    eventType: 'EntityChange',
    source: 'CatalogDbContext',
    userId: TEST_USER.sub,
    tenantId: TEST_USER.tenant,
    occurredAtUtc: new Date().toISOString(),
  }
  await page.route('**/api/v1/audits**', route => {
    const request = route.request()
    expect(request.method()).toBe('GET')
    auditReads.push(new URL(request.url()).searchParams)
    return route.fulfill({ json: paged([catalogChange], { pageSize: 25 }) })
  })

  if (online) {
    await mockJsonResponse(page, '**/api/v1/sse/token', { token: 'activity-fixture' }, { method: 'POST' })
    let sent = false
    await page.route('**/api/v1/sse/stream**', route => {
      const request = route.request()
      expect(request.method()).toBe('GET')
      expect(new URL(request.url()).searchParams.get('token')).toBe('activity-fixture')
      // Reload and reconnect must not replay an event from the previous connection.
      if (sent) return route.fulfill({ status: 204 })
      sent = true
      const data = JSON.stringify({ productId: 'sample-mug' })
      return route.fulfill({
        contentType: 'text/event-stream',
        body: `event: ProductCreated\ndata: ${data}\n\n`,
      })
    })
  }

  await page.goto('/activity')
  await expect(page.getByRole('heading', { name: 'Live activity', exact: true })).toBeVisible()
  const live = page.getByRole('region', { name: 'Live', exact: true })
  const history = page.getByRole('region', { name: 'Recent history', exact: true })
  return {
    auditReads,
    live,
    history,
    creation: live.getByText('ProductCreated', { exact: true }),
    change: history.getByText('changed catalog records', { exact: true }),
    emptyStream: live.getByRole('status').getByRole('heading', { name: /no events yet|listening/i }),
  }
}

test('a reload clears the live stream and retrieves the catalog history again', async ({ page }) => {
  const { auditReads, history, creation, change, emptyStream } = await openActivity(page)
  await expect(creation).toBeVisible()
  await expect(change).toBeVisible()
  await expect(history).not.toContainText('ProductCreated')
  expect(auditReads).toHaveLength(1)

  await Promise.all([page.waitForResponse('**/api/v1/sse/stream**'), page.reload()])
  await expect(change).toBeVisible()
  await expect(history).not.toContainText('ProductCreated')
  await expect(emptyStream).toBeVisible()
  await expect(creation).toHaveCount(0)
  expect(auditReads).toHaveLength(2)
})

test('history requests the latest 25 audits excluding per-request activity', async ({ page }) => {
  const { change, auditReads } = await openActivity(page)
  await expect(change).toBeVisible()
  expect(auditReads).toHaveLength(1)
  expect(auditReads[0].getAll('ExcludeEventType')).toEqual(['Activity'])
  expect(auditReads[0].getAll('PageSize')).toEqual(['25'])
})

test('refreshing visible history results in exactly one additional read', async ({ page }) => {
  const { auditReads, history, change } = await openActivity(page)
  await expect(change).toBeVisible()
  expect(auditReads).toHaveLength(1)
  await Promise.all([
    page.waitForResponse('**/api/v1/audits**'),
    history.getByRole('button', { name: 'Refresh history' }).click(),
  ])
  await expect(change).toBeVisible()
  expect(auditReads).toHaveLength(2)
})

test('a viewer without audit access receives live events without requesting history', async ({ page }) => {
  const { history, creation, auditReads } = await openActivity(page, { canRead: false })
  const notice = page.getByRole('region', { name: 'Showing live events only' })
  await expect(notice).toBeVisible()
  await expect(notice).toContainText('needs the Audit trail permission')
  await expect(creation).toBeVisible()
  await expect(history).toHaveCount(0)
  expect(auditReads).toHaveLength(0)
})

test('the offline stream explains why events are absent', async ({ page }) => {
  // The default shell aborts SSE requests before a stream can open.
  const { live, emptyStream } = await openActivity(page, { online: false })
  await expect(emptyStream).toBeVisible()
  await expect(live.getByRole('status')).toContainText(/not connected|listening/i)
})
