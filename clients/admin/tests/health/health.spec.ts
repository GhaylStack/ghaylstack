import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { ADMIN_PERMS, installAdminShellMocks } from '../helpers/shell-mocks'

async function inspectHealth(page: Page, postgres: 'Healthy' | 'Unhealthy') {
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...ADMIN_PERMS] })
  await installAdminShellMocks(page)
  const unavailable = postgres === 'Unhealthy'
  const ready = {
    status: postgres,
    results: [
      {
        name: 'npgsql',
        status: postgres,
        description: unavailable ? 'Connection refused by database' : 'Accepting connections',
        durationMs: 8,
      },
      { name: 'redis', status: 'Healthy', durationMs: 4 },
    ],
  }

  // The application document at /health must still come from the local web server.
  await mockJsonResponse(page, '**/health/live', { status: 'Healthy', results: [] }, { method: 'GET' })
  await mockJsonResponse(page, '**/health/ready', ready, { method: 'GET', status: unavailable ? 503 : 200 })
  await page.goto('/health')
  const main = page.getByRole('main')
  await expect(main.getByRole('heading', { name: 'Health', exact: true })).toBeVisible()
  await expect(main.getByRole('heading', { name: 'Liveness Healthy', exact: true })).toBeVisible()
  return main
}

test('Healthy probes report database and cache checks alongside their summary', async ({ page }) => {
  const main = await inspectHealth(page, 'Healthy')
  for (const label of ['Liveness', 'Readiness', 'Checks healthy', 'Checks failing']) {
    await expect(main.getByText(label, { exact: true })).toBeVisible()
  }
  for (const name of ['Readiness Healthy', 'npgsql Healthy', 'redis Healthy']) {
    await expect(main.getByRole('heading', { name, exact: true })).toBeVisible()
  }
})

test('Readiness 503 retains the database check and its connection error', async ({ page }) => {
  const main = await inspectHealth(page, 'Unhealthy')
  await expect(main.getByRole('heading', { name: 'Readiness Unhealthy', exact: true })).toBeVisible()
  await expect(main.getByRole('heading', { name: 'npgsql Unhealthy', exact: true })).toBeVisible()
  await expect(main.getByText('Connection refused by database', { exact: true })).toBeVisible()
})
