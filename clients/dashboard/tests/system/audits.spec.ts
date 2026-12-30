import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const listPath = '/api/v1/audits'
const registration = 'api.identity.RegisterUser'
const creation = 'api.catalog.CreateProduct'

function event(source: string, tags: number | string = 0) {
  return {
    id: 'c7194044-d121-433b-9182-acf42e09411c',
    source,
    tags,
    eventType: source === registration ? 'Security' : 'EntityChange',
    severity: 'Information',
    userId: TEST_USER.sub,
    userName: TEST_USER.firstName,
    tenantId: TEST_USER.tenant,
    occurredAtUtc: new Date(Date.now() - 60_000).toISOString(),
  }
}

type Entry = ReturnType<typeof event>

async function showAudits(page: Page, item?: Entry) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.AuditTrails.View'])
  const rows = item ? [item] : []
  await page.route(url => url.pathname === listPath, route =>
    route.fulfill({ json: paged(rows) }),
  )
  await page.route(url => url.pathname === `${listPath}/summary`, route =>
    route.fulfill({
      json: {
        eventsByType: item ? { [item.eventType]: 1 } : {},
        eventsBySeverity: item ? { [item.severity]: 1 } : {},
        eventsBySource: item ? { [item.source]: 1 } : {},
        eventsByTenant: item ? { [item.tenantId]: 1 } : {},
      },
    }),
  )
  if (item) {
    await page.route(url => url.pathname === `${listPath}/${item.id}`, route =>
      route.fulfill({
        json: {
          ...item,
          receivedAtUtc: new Date().toISOString(),
          payload: { action: item.source, outcome: 'accepted' },
        },
      }),
    )
  }
  await page.goto('/system/audits')
  await expect(page.getByRole('heading', { name: 'Audit trail', level: 1, exact: true })).toBeVisible()
}

async function inspectRow(page: Page, item: Entry) {
  const row = page.getByRole('row').filter({ hasText: item.source })
  await expect(row).toBeVisible()
  await Promise.all([
    page.waitForRequest(request =>
      request.method() === 'GET' && new URL(request.url()).pathname === `${listPath}/${item.id}`,
    ),
    row.getByRole('button', { name: item.source, exact: true }).click(),
  ])
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  return dialog
}

for (const tags of ['PiiMasked, Authorization', 65, '65']) {
  test(`registration detail distinguishes authorization from authentication for ${JSON.stringify(tags)}`, async ({ page }) => {
    const entry = event(registration, tags)
    await showAudits(page, entry)
    const dialog = await inspectRow(page, entry)
    await expect(dialog.getByText('PII masked', { exact: true })).toBeVisible()
    await expect(dialog.getByText('Authz', { exact: true })).toBeVisible()
    await expect(dialog.getByText('Auth', { exact: true })).toHaveCount(0)
  })
}

test('the desktop audit table reports a single registration', async ({ page }) => {
  await showAudits(page, event(registration))
  const row = page.getByRole('row').filter({ hasText: registration })
  await expect(row.getByText(registration, { exact: true })).toBeVisible()
  await expect(page.getByText('1 event found', { exact: true })).toBeVisible()
})

test('an empty audit window suggests expanding the range', async ({ page }) => {
  await showAudits(page)
  await expect(page.getByRole('heading', { name: /no audits in this window/i })).toBeVisible()
  await expect(page.getByText(/widen.*range/i)).toBeVisible()
})

test('the Security filter requests just security events', async ({ page }) => {
  await showAudits(page, event(registration))
  await expect(page.getByRole('row').filter({ hasText: registration })).toBeVisible()
  const [filtered] = await Promise.all([
    page.waitForRequest(request =>
      request.method() === 'GET' && new URL(request.url()).pathname === listPath,
    ),
    page.getByRole('button', { name: 'Security', exact: true }).click(),
  ])
  const url = new URL(filtered.url())
  expect(url.searchParams.getAll('EventType')).toEqual(['Security'])
})

test('a product creation opens identity and payload sections in its detail dialog', async ({ page }) => {
  const entry = event(creation)
  await showAudits(page, entry)
  const dialog = await inspectRow(page, entry)
  await expect(dialog.getByRole('heading', { name: 'Identity', exact: true })).toBeVisible()
  await expect(dialog.getByRole('heading', { name: 'Payload', exact: true })).toBeVisible()
})
