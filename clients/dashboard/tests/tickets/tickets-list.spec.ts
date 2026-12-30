import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks, paged } from '../helpers/shell-mocks'

const mobile = {
  id: 'aa13ac65-0110-407c-be42-213fcb473b8b',
  number: 'TK-1',
  title: 'Mobile login returns to the welcome screen',
  priority: 'High',
  status: 'Open',
  createdAt: '2026-05-20T08:45:00Z',
}
const report = {
  id: '1c2c689e-934e-41e1-8436-d49f09722e89',
  number: 'TK-2',
  title: 'CSV export drops the final column',
  priority: 'Critical',
  status: 'InProgress',
  createdAt: '2026-05-19T08:45:00Z',
}
const endpoint = '/api/v1/tickets'

async function visitTickets(page: Page, tickets = [mobile, report]) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Tickets.View', 'Permissions.Tickets.Create'])
  await mockJsonResponse(page, '**/api/v1/identity/users/search**', paged([]))
  await page.route(url => url.pathname === endpoint, route => {
    const query = new URL(route.request().url()).searchParams
    const matches = tickets.filter(ticket =>
      ticket.title.toLowerCase().includes(query.get('search') ?? '') &&
      (!query.has('status') || ticket.status === query.get('status')),
    )
    return route.fulfill({ json: paged(matches) })
  })
  await page.goto('/tickets')
}

function subject(page: Page, title: string) {
  return page.getByRole('table').getByText(title, { exact: true })
}

function nextQuery(page: Page) {
  return page.waitForRequest(request =>
    request.method() === 'GET' && new URL(request.url()).pathname === endpoint,
  )
}

test('each ticket shows its own priority and progress', async ({ page }) => {
  await visitTickets(page)
  await expect(page.getByRole('heading', { name: /^Tickets\b/, level: 1 })).toBeVisible()
  const login = page.getByRole('row').filter({ hasText: mobile.title })
  await expect(login.getByText(mobile.title, { exact: true })).toBeVisible()
  await expect(login.getByText('TK-1', { exact: true })).toBeVisible()
  await expect(login.getByText('High', { exact: true })).toBeVisible()
  await expect(login.getByText('Open', { exact: true })).toBeVisible()
  const csv = page.getByRole('row').filter({ hasText: report.title })
  await expect(csv.getByText(report.title, { exact: true })).toBeVisible()
  await expect(csv.getByText('Critical', { exact: true })).toBeVisible()
  await expect(csv.getByText('In progress', { exact: true })).toBeVisible()
})

test('an empty queue invites the member to open a first ticket', async ({ page }) => {
  await visitTickets(page, [])
  await expect(page.getByRole('heading', { name: 'No tickets yet', exact: true })).toBeVisible()
  await expect(page.getByText(/^Open the first ticket to start tracking work\./)).toBeVisible()
})

test('search sends the entered csv term and leaves the export result', async ({ page }) => {
  await visitTickets(page)
  await expect(subject(page, mobile.title)).toBeVisible()
  const [query] = await Promise.all([
    nextQuery(page),
    page.getByRole('searchbox', { name: /find by number/i }).fill('csv'),
  ])
  expect(new URL(query.url()).searchParams.getAll('search')).toEqual(['csv'])
  await expect(subject(page, mobile.title)).toBeHidden()
  await expect(subject(page, report.title)).toBeVisible()
})

test('selecting Open in the status group requests only open tickets', async ({ page }) => {
  await visitTickets(page)
  await expect(subject(page, mobile.title)).toBeVisible()
  await expect(subject(page, report.title)).toBeVisible()
  const status = page.getByRole('group', { name: 'Status filter', exact: true })
  const [query] = await Promise.all([
    nextQuery(page),
    status.getByRole('button', { name: 'Open', exact: true }).click(),
  ])
  expect(new URL(query.url()).searchParams.getAll('status')).toEqual(['Open'])
  await expect(subject(page, report.title)).toBeHidden()
  await expect(subject(page, mobile.title)).toBeVisible()
})

test('New ticket opens a dialog with a title field', async ({ page }) => {
  await visitTickets(page)
  await page.getByRole('button', { name: 'New ticket' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  await expect(dialog.getByText(/open a ticket/i)).toBeVisible()
  await expect(dialog.getByRole('textbox', { name: /title/i })).toBeVisible()
})
