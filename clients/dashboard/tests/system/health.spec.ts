import { expect, test, type Page } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'
import { mockJsonResponse } from '../helpers/api-mocks'

type Status = 'Healthy' | 'Unhealthy'
type Dependency = {
  name: string
  status: Status
  durationMs: number
  description: string
  details?: Record<string, unknown>
}

const database: Dependency = {
  name: 'postgres-db',
  status: 'Healthy',
  durationMs: 15,
  description: 'Probe query succeeded.',
  details: { connections: 3 },
}

const cache: Dependency = {
  name: 'redis',
  status: 'Healthy',
  durationMs: 4,
  description: 'Ping returned.',
}

async function openReadiness(page: Page, status: Status, results: Dependency[]) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await mockJsonResponse(page, '**/health/ready', { status, results }, {
    method: 'GET',
    status: status === 'Healthy' ? 200 : 503,
  })
  await page.goto('/system/health')
}

test('a healthy probe identifies both operational dependencies', async ({ page }) => {
  await openReadiness(page, 'Healthy', [database, cache])
  await expect(page.getByRole('heading', { name: 'All systems operational', exact: true })).toBeVisible()
  const dependencies = page.getByRole('region', { name: 'Dependencies' })
  await expect(dependencies.getByRole('heading', { name: 'Dependencies', level: 2 })).toBeVisible()
  for (const name of ['postgres-db', 'redis']) {
    const heading = dependencies.getByRole('heading', { name, level: 3 })
    await expect(heading).toBeVisible()
    await expect(heading.getByText('Healthy', { exact: true })).toBeVisible()
  }
})

test('a failed cache probe reports a disruption', async ({ page }) => {
  const stalled: Dependency = {
    ...cache,
    status: 'Unhealthy',
    description: 'No response before timeout.',
    durationMs: 2100,
  }
  await openReadiness(page, 'Unhealthy', [database, stalled])
  await expect(page.getByRole('heading', { name: 'Disruption detected', exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'redis Unhealthy', level: 3 })).toBeVisible()
})

test('an empty readiness report explains the lack of registered checks', async ({ page }) => {
  await openReadiness(page, 'Healthy', [])
  await expect(page.getByRole('heading', { name: 'No checks registered', exact: true })).toBeVisible()
  await expect(page.getByText('None are reporting yet.')).toBeVisible()
})

test('opening the hangfire dependency reveals its latency budget and server count', async ({ page }) => {
  const worker: Dependency = {
    name: 'hangfire',
    status: 'Healthy',
    description: 'Worker heartbeat received.',
    durationMs: 41,
    details: { serverCount: 7 },
  }
  await openReadiness(page, 'Healthy', [worker])
  const row = page.getByRole('article').filter({ hasText: 'hangfire' })
  const toggle = row.getByRole('button', { name: 'hangfire' })
  await expect(toggle).toBeVisible()
  await expect(row.getByText('serverCount', { exact: true })).toBeHidden()
  await toggle.click()
  await expect(row.getByText(worker.description, { exact: true })).toBeVisible()
  await expect(row.getByText('Latency budget', { exact: true })).toBeVisible()
  await expect(row.getByRole('meter', { name: 'Latency budget' })).toBeVisible()
  await expect(row.getByText('serverCount', { exact: true })).toBeVisible()
  await expect(row.getByRole('definition')).toHaveText('7')
})
