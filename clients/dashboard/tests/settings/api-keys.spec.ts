import { readFile } from 'node:fs/promises'
import { dirname, resolve } from 'node:path'
import { expect, test } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  await page.goto('/settings/api-keys')
})

test('the API keys panel explains why personal and service credentials are unavailable', async ({ page }) => {
  const panel = page.getByRole('region', { name: 'API keys' })
  await expect(panel.getByRole('heading', { name: 'API keys', exact: true })).toBeVisible()
  const status = panel.getByRole('status')
  await expect(status.getByRole('heading', {
    name: "API keys aren't available yet.",
    exact: true,
  })).toBeVisible()
  await expect(status.getByText(/personal access tokens and service-to-service API keys/i)).toBeVisible()
})

test('the English panel has a roadmap button', async ({ page }) => {
  await expect(page.getByRole('button', { name: 'View roadmap', exact: true })).toBeVisible()
})

for (const [locale, language, label] of [
  ['en-US', 'en', 'View roadmap'],
  ['ar-OM', 'ar', 'عرض خارطة الطريق'],
] as const) {
  test.describe(locale, () => {
    test.use({ locale })

    test('the roadmap opens the matching document without access to its opener', async ({ page, context }) => {
      const doc = `docs/${language}/roadmap.md`
      const markdown = await readFile(resolve(dirname(test.info().file), '../../../..', doc), 'utf8')
      const [title] = markdown.split(/\r?\n/, 1)
      expect(title).toMatch(/^# \S/)
      const target = `https://github.com/GhaylStack/ghaylstack/blob/main/${doc}`
      const origin = new URL(page.url()).origin

      // A new tab's first navigation is intercepted at the context level.
      await context.route('**/*', route => {
        const url = route.request().url()
        if (new URL(url).origin === origin) return route.fallback()
        if (url !== target) return route.abort()
        return route.fulfill({ contentType: 'text/plain; charset=utf-8', body: title })
      })
      const opened = page.waitForEvent('popup')
      await page.getByRole('button', { name: label, exact: true }).click()
      const popup = await opened
      await expect(popup).toHaveURL(target)
      await expect(popup.locator('body')).toContainText(title)
      expect(await popup.evaluate(() => window.opener === null)).toBe(true)
    })
  })
}
