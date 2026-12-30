import { randomUUID } from 'node:crypto'
import { defineConfig, devices } from '@playwright/test'

const baseURL = 'http://localhost:5173'
const ci = Boolean(process.env.CI)
const interactionBudget = 10_000

export default defineConfig({
  testDir: './tests',
  fullyParallel: true,
  projects: [{ name: 'chromium', use: devices['Desktop Chrome'] }],
  use: {
    baseURL,
    trace: 'on-first-retry',
    actionTimeout: interactionBudget,
    navigationTimeout: 15_000,
  },
  expect: { timeout: interactionBudget },
  forbidOnly: ci,
  retries: ci ? 2 : 0,
  ...(ci && { workers: 2 }),
  reporter: ci ? [['github'], ['html', { open: 'never' }]] : [['list']],
  webServer: {
    url: baseURL,
    command: 'npm run dev',
    env: { GHAYL_LOCAL_DEMO_PASSWORD: randomUUID() },
    reuseExistingServer: !ci,
    timeout: 60_000,
    stdout: 'ignore',
    stderr: 'pipe',
  },
})
