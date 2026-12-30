import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks, paged } from '../helpers/shell-mocks'

const subscription = {
  id: 'f362c754-be46-4cb5-8c84-1c626d45ff55',
  url: 'https://rivers.invalid/hook',
  events: ['tenant.created'],
  isActive: true,
  createdAtUtc: '2026-09-10T09:00:00Z',
}
const delivered = {
  id: '6a6ff263-2621-4f49-9495-721c6c9d598b',
  subscriptionId: subscription.id,
  eventType: 'tenant.created',
  success: true,
  httpStatusCode: 200,
  attemptCount: 1,
}

const api = '**/api/v1/webhooks/subscriptions'
const detailPath = '/webhooks/' + subscription.id
const deliveriesApi = api + '/' + subscription.id + '/deliveries?*'

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  await page.route('https://*.invalid/**', route => route.abort())
})

async function showList(page: Page, subscriptions: typeof subscription[]) {
  const data = paged(subscriptions, { pageSize: 50 })
  await mockJsonResponse(page, api + '?*', data, { method: 'GET' })
  await page.goto('/webhooks')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Webhooks', exact: true })).toBeVisible()
  return main
}

async function showSubscription(page: Page, deliveries: typeof delivered[]) {
  const history = paged(deliveries, { pageSize: 25 })
  await mockJsonResponse(page, deliveriesApi, history, { method: 'GET' })
  await page.goto(detailPath)
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: subscription.url, exact: true })).toBeVisible()
  return main
}

test('The list identifies the destination, subscribed event and creation action', async ({ page }) => {
  const main = await showList(page, [subscription])
  const link = main.getByRole('link', { name: subscription.url, exact: true })
  await expect(link).toBeVisible()
  await expect(link).toHaveAttribute('href', detailPath)
  await expect(main.getByText('tenant.created', { exact: true })).toBeVisible()
  await expect(main.getByRole('button', { name: 'New subscription', exact: true })).toBeVisible()
})

test('An empty list explains subscription setup and automatic retries', async ({ page }) => {
  const main = await showList(page, [])
  const title = 'No webhook subscriptions yet.'
  const guidance =
    "Add an endpoint and pick which events should fire. We'll retry failed deliveries automatically."
  await expect(main.getByRole('heading', { name: title, exact: true })).toBeVisible()
  await expect(main.getByText(guidance, { exact: true })).toBeVisible()
})

test('Detail includes endpoint configuration and an HTTP 200 delivery', async ({ page }) => {
  await mockJsonResponse(page, api + '?*', paged([subscription], { pageSize: 25 }), { method: 'GET' })
  const main = await showSubscription(page, [delivered])
  await expect(main.getByRole('heading', { name: 'Endpoint', exact: true })).toBeVisible()
  await expect(main.getByRole('heading', { name: 'Deliveries', exact: true })).toBeVisible()
  await expect(main.locator('.badge').getByText('tenant.created', { exact: true })).toBeVisible()
  const attempts = main.getByRole('table', { name: 'Deliveries', exact: true })
  await expect(attempts.getByRole('cell', { name: 'tenant.created', exact: true })).toBeVisible()
  await expect(attempts.getByRole('cell', { name: 'OK HTTP 200', exact: true })).toBeVisible()
})

test('Direct detail navigation follows exactly two pages to locate its subscription', async ({ page }) => {
  const visited: number[] = []
  await page.route(url => url.pathname === '/api/v1/webhooks/subscriptions', route => {
    const request = route.request()
    expect(request.method()).toBe('GET')
    const params = new URL(request.url()).searchParams
    const pageNumber = Number(params.get('pageNumber'))
    const pageSize = Number(params.get('pageSize'))
    expect(Number.isInteger(pageSize)).toBe(true)
    expect(pageSize).toBeGreaterThanOrEqual(1)
    expect(pageSize).toBeLessThanOrEqual(100)
    visited.push(pageNumber)
    expect(pageNumber).toBe(visited.length)
    expect(pageNumber).toBeLessThanOrEqual(2)
    const entries = pageNumber === 2
      ? [subscription]
      : Array.from({ length: pageSize }, (_, index) => ({
          ...subscription,
          id: 'other-' + index,
          url: 'https://rivers.invalid/other-' + index,
        }))
    return route.fulfill({ json: paged(entries, { pageNumber, pageSize, totalCount: pageSize + 1 }) })
  })
  await showSubscription(page, [])
  expect(visited).toEqual([1, 2])
})

test('Empty delivery history suggests a test and waiting for an event', async ({ page }) => {
  await mockJsonResponse(page, api + '?*', paged([subscription], { pageSize: 25 }), { method: 'GET' })
  const main = await showSubscription(page, [])
  const name = 'No deliveries yet. Try the test button above, or wait for matching events to fire.'
  await expect(main.getByRole('heading', { name, exact: true })).toBeVisible()
  await expect(main.getByText('tenant.created', { exact: true })).toBeVisible()
})
