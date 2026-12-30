import { globSync, readFileSync } from 'node:fs'
import { expect, test, type Page } from '@playwright/test'
import * as ts from 'typescript'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks, paged } from '../helpers/shell-mocks'

async function showTickets(page: Page, total: number) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, ['Permissions.Tickets.View'])
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...DEFAULT_PROFILE, locale: 'ar-OM' })
  const tickets = Array.from({ length: total }, (_, i) => ({
    id: 'ticket-' + i,
    number: i + 1,
    title: 'مراجعة الطلب ' + (i + 1),
    subject: 'مراجعة الطلب ' + (i + 1),
    status: 'Open',
    priority: 'Normal',
    createdAt: '2026-04-01T00:00:00Z',
    createdBy: TEST_USER.sub,
  }))
  await page.route(url => url.pathname === '/api/v1/tickets', route =>
    route.request().method() === 'GET' ? route.fulfill({ json: paged(tickets) }) : route.fallback(),
  )
  await mockJsonResponse(page, '**/api/v1/**/users/search**', paged([]))
  await page.goto('/tickets?culture=ar-OM')
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar-OM')
}

test('Arabic plural count renders without untranslated unit keys', async ({ page }) => {
  await showTickets(page, 3)
  await expect(page.getByText('3 تذاكر', { exact: true })).toBeVisible()
  await expect(page.getByText(/unit\./).filter({ visible: true })).toHaveCount(0)
})

test('one ticket uses the singular noun', async ({ page }) => {
  await showTickets(page, 1)
  await expect(page.getByText('1 تذكرة', { exact: true })).toBeVisible()
})

test('each JSX unit and the implicit item have singular and plural forms', () => {
  const units = new Set(['item'])
  function collect(node: ts.Node) {
    if (ts.isJsxAttribute(node) && ts.isIdentifier(node.name) && node.name.text === 'unit') {
      const value = node.initializer
      const literal = value && ts.isJsxExpression(value) ? value.expression : value
      if (literal && ts.isStringLiteralLike(literal) && /^[a-z]+$/i.test(literal.text)) {
        units.add(literal.text)
      }
    }
    ts.forEachChild(node, collect)
  }
  for (const file of globSync('src/**/*.tsx')) {
    collect(ts.createSourceFile(file, readFileSync(file, 'utf8'), ts.ScriptTarget.Latest))
  }
  expect(units.size).toBeGreaterThan(1)
  for (const locale of ['en-US', 'ar-OM']) {
    const common = JSON.parse(readFileSync('src/locales/' + locale + '/common.json', 'utf8'))
    for (const token of units) {
      for (const suffix of ['one', 'other']) {
        const key = 'unit.' + token + '_' + suffix
        expect(common[key], locale + ' ' + key).toMatch(/\S/)
      }
    }
  }
})
