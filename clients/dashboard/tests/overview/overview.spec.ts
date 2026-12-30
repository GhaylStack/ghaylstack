import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

async function signIn(page: Page, permissions: string[] = []) {
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installShellMocks(page, permissions)
}

type OverviewOptions = {
  auditAccess?: boolean
  expiry?: 'InGrace' | 'Expired'
}

async function openOverview(page: Page, { auditAccess, expiry }: OverviewOptions = {}) {
  // The shell supplies empty usage, a null subscription and the active Acme tenant.
  await signIn(page, auditAccess ? ['Permissions.AuditTrails.View'] : [])
  await mockJsonResponse(page, '**/health/ready', { status: 'Healthy', entries: {} }, { method: 'GET' })
  if (expiry) {
    const day = 86_400_000
    const now = Date.now()
    const active = expiry === 'InGrace'
    const validUntil = now - (active ? 1 : 9) * day
    await mockJsonResponse(page, '**/api/v1/tenants/me/status**', {
      id: TEST_USER.tenant,
      name: 'Acme Corp',
      adminEmail: 'admin@acme.com',
      plan: 'Scale',
      isActive: active,
      expiryState: expiry,
      validUpto: new Date(validUntil).toISOString(),
      graceEndsUtc: new Date(validUntil + 7 * day).toISOString(),
      issuer: null,
      hasConnectionString: false,
    }, { method: 'GET' })
  }

  const tokenIssue = {
    id: 'token-audit-001',
    tenantId: TEST_USER.tenant,
    userId: TEST_USER.sub,
    eventType: 'Activity',
    source: 'api.identity.IssueJwtToken',
    occurredAtUtc: new Date().toISOString(),
  }
  const calls: string[] = []
  await page.route('**/api/v1/audits**', route => {
    calls.push(route.request().method())
    return route.fulfill({ json: paged([tokenIssue], { pageSize: 5 }) })
  })

  await page.goto('/')
  const main = page.getByRole('main')
  const audits = main.getByRole('region', { name: 'Recent audits' })
  return { main, audits, calls }
}

test.describe('Tenant overview', () => {
  test.use({ timezoneId: 'Asia/Muscat' })

  for (const [hour, greeting] of [['09', 'morning'], ['14', 'afternoon'], ['20', 'evening']] as const) {
    test(`the ${greeting} greeting addresses the member and shows all summary labels`, async ({ page }) => {
      // Use yesterday to avoid advancing past the synthetic session's expiry.
      const day = new Date(Date.now() - 86_400_000).toISOString().slice(0, 10)
      await page.clock.setFixedTime(new Date(`${day}T${hour}:00:00+04:00`))
      const { main } = await openOverview(page)
      await expect(main.getByRole('heading', {
        level: 1,
        name: new RegExp(`^Good ${greeting}, ${TEST_USER.firstName}\\b`),
      })).toBeVisible()
      for (const label of ['Plan', 'Resources', 'Live events']) {
        await expect(main.getByText(label, { exact: true })).toBeVisible()
      }
    })
  }

  test('audit, resource and status panels appear before usage has been recorded', async ({ page }) => {
    const { main, audits } = await openOverview(page)
    const usage = main.getByRole('region', { name: 'Usage by resource' })
    await expect(audits).toBeVisible()
    await expect(main.getByRole('region', { name: 'System status' })).toBeVisible()
    await expect(usage.getByRole('heading', { name: 'No usage captured yet' })).toBeVisible()
    await expect(usage.getByRole('status')).toContainText('Consumption will appear here as snapshots are recorded')
  })

  test('the permission notice replaces audit data without an error or a request', async ({ page }) => {
    const errors: Error[] = []
    page.on('pageerror', error => errors.push(error))
    const { main, audits, calls } = await openOverview(page)
    await expect(audits.getByRole('heading', { name: 'No access to audits' })).toBeVisible()
    await expect(audits.getByRole('status')).toContainText('Recent audits need the Audit trail permission')
    await expect(main.getByRole('region', { name: 'System status' })).toContainText('Healthy')
    await expect(audits.getByRole('link', { name: 'See all' })).toHaveCount(0)
    await expect(page.getByText(/failure|could not load/i)).toHaveCount(0)
    expect(calls).toEqual([])
    expect(errors).toEqual([])
  })

  test('an audit reader sees the event source and a link to the full trail', async ({ page }) => {
    const { audits, calls } = await openOverview(page, { auditAccess: true })
    await expect(audits.getByText('api.identity.IssueJwtToken', { exact: true })).toBeVisible()
    await expect(audits.getByRole('link', { name: 'See all' })).toBeVisible()
    expect(calls).toEqual(['GET'])
  })

  for (const width of [1280, 2200]) {
    test(`all quick actions fit their tiles at ${width} × 800`, async ({ page }) => {
      await page.setViewportSize({ width, height: 800 })
      const { main } = await openOverview(page)
      const links = main.getByRole('region', { name: 'Quick actions' }).getByRole('link')
      await expect(links).toHaveCount(4)
      await page.evaluate(() => document.fonts.ready.then(() => undefined))
      const columns = new Set<number>()
      for (const link of await links.all()) {
        await expect(link).toBeVisible()
        columns.add(await link.evaluate(node => Math.round(node.getBoundingClientRect().left)))
        for (const [tag, maxLines] of [['strong', 1], ['p', 2]] as const) {
          const text = link.locator(tag)
          await expect(text).toBeVisible()
          const metrics = await text.evaluate(node => {
            const range = document.createRange()
            range.selectNodeContents(node)
            const rows = Array.from(range.getClientRects(), rect => Math.round(rect.top))
            return {
              label: node.textContent,
              overflow: node.scrollWidth - node.clientWidth,
              lines: new Set(rows).size,
            }
          })
          expect(metrics.overflow, metrics.label ?? tag).toBe(0)
          expect(metrics.lines, metrics.label ?? tag).toBeGreaterThan(0)
          expect(metrics.lines, metrics.label ?? tag).toBeLessThanOrEqual(maxLines)
        }
      }
      expect(columns.size).toBeLessThanOrEqual(2)
    })
  }

  test('the first-run heading uses the tenant display name', async ({ page }) => {
    const { main } = await openOverview(page)
    await expect(main.getByRole('heading', { name: 'Welcome to Acme Corp' })).toBeVisible()
    await expect(main.getByRole('heading', { name: /^(?:Welcome to )?acme$/i })).toHaveCount(0)
  })

  test('an active tenant past its validity date sees the end of grace', async ({ page }) => {
    const { main } = await openOverview(page, { expiry: 'InGrace' })
    await expect(main.getByText('Valid for', { exact: true })).toBeVisible()
    await expect(main.getByText(/grace ends/i)).toBeVisible()
  })

  test('an inactive tenant past the grace period sees an expired plan', async ({ page }) => {
    const { main } = await openOverview(page, { expiry: 'Expired' })
    await expect(main.getByText('Valid for', { exact: true })).toBeVisible()
    await expect(main.getByText('Expired', { exact: true })).toBeVisible()
  })
})

function monthlyInvoice(month: number, amount: number) {
  const period = `2026-${String(month).padStart(2, '0')}`
  return {
    id: `statement-${period}`,
    tenantId: TEST_USER.tenant,
    invoiceNumber: `ACME-${period}-001`,
    periodYear: 2026,
    periodMonth: month,
    purpose: 'Monthly',
    status: 'Issued',
    issuedAtUtc: `${period}-01T12:00:00Z`,
    dueAtUtc: `${period}-28T12:00:00Z`,
    currency: 'USD',
    subtotalAmount: amount,
    lineItems: [{ description: 'Monthly subscription', amount }],
  }
}

const may = monthlyInvoice(5, 51.25)
const april = monthlyInvoice(4, 48.75)

async function openInvoices(page: Page, statements: (typeof may)[]) {
  await signIn(page)
  await page.route('**/api/v1/billing/invoices/me**', route => {
    const request = route.request()
    expect(request.method()).toBe('GET')
    const pageNumber = Number(new URL(request.url()).searchParams.get('pageNumber'))
    const rows = statements.slice(pageNumber - 1, pageNumber)
    return route.fulfill({
      json: paged(rows, {
        pageNumber,
        pageSize: 1,
        totalCount: statements.length,
        totalPages: Math.max(1, statements.length),
      }),
    })
  })
  await page.goto('/invoices')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Invoices', exact: true })).toBeVisible()
  return main
}

test.describe('Monthly invoices', () => {
  test('an issued invoice displays its number, status and amount in the same row', async ({ page }) => {
    const main = await openInvoices(page, [may])
    const row = main.getByRole('row').filter({ hasText: may.invoiceNumber })
    await expect(row.getByRole('link', { name: may.invoiceNumber })).toBeVisible()
    await expect(row.getByRole('cell', { name: 'Issued', exact: true })).toBeVisible()
    await expect(row.getByRole('cell', { name: '$51.25', exact: true })).toBeVisible()
  })

  test('a tenant with no billing history learns when invoices will appear', async ({ page }) => {
    const main = await openInvoices(page, [])
    await expect(main.getByRole('heading', { name: 'No invoices yet' })).toBeVisible()
    await expect(main.getByRole('status')).toContainText('Once your tenant has been billed for a period, invoices will appear here.')
  })

  test('an unmatched number replaces a visible row with search feedback', async ({ page }) => {
    const main = await openInvoices(page, [may])
    const number = main.getByRole('link', { name: may.invoiceNumber })
    await expect(number).toBeVisible()
    await main.getByRole('searchbox', { name: /Search by invoice number/ }).fill('ACME-9090-09')
    await expect(main.getByRole('heading', { name: 'No invoices found' })).toBeVisible()
    await expect(main.getByRole('status')).toContainText('Nothing matches "ACME-9090-09"')
    await expect(main.getByRole('heading', { name: 'No invoices yet' })).toHaveCount(0)
    await expect(number).toHaveCount(0)
  })

  test('next page loads the April statement after the May statement', async ({ page }) => {
    const main = await openInvoices(page, [may, april])
    const pager = main.getByRole('navigation')
    const latest = main.getByRole('link', { name: may.invoiceNumber })
    const previous = main.getByRole('link', { name: april.invoiceNumber })
    await expect(latest).toBeVisible()
    await expect(previous).toHaveCount(0)
    await expect(main.getByText('Showing 1 of 2 invoices', { exact: true })).toBeVisible()
    await expect(pager.getByText('Page 1 of 2', { exact: true })).toBeVisible()
    await pager.getByRole('button', { name: 'Next page' }).click()
    await expect(previous).toBeVisible()
    await expect(main.getByRole('cell', { name: '$48.75', exact: true })).toBeVisible()
    await expect(latest).toHaveCount(0)
    await expect(pager.getByText('Page 2 of 2', { exact: true })).toBeVisible()
  })
})
