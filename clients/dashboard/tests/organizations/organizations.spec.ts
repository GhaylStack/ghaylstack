import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'
import { THEME } from '../helpers/tenant-theme'

const view = 'Permissions.Organizations.View'
const hierarchy = 'Permissions.Organizations.ManageHierarchy'
const members = 'Permissions.Organizations.ManageMembers'
const grants = 'Permissions.Organizations.ManageGrants'
const viewTheme = 'Permissions.Tenants.ViewTheme'
const team = { id: 'team', name: 'Team', arabicName: 'فريق' }
const unit = {
  id: 'west-gate',
  typeId: team.id,
  name: 'West gate',
  arabicName: 'البوابة الغربية',
  code: 'WEST',
  parentId: null,
  description: null,
  isActive: true,
  sortOrder: 1,
}
const pagePath = `/organizations/units/${unit.id}`
const api = '/api/v1/organizations'
const detail = `/api/v1${pagePath}`
const get = { method: 'GET' }

async function prepare(page: Page, rights: string[], locale = 'en-US', scopedMembers = false) {
  const requests: Array<{ method: string, path: string }> = []
  page.on('request', request => {
    const { pathname, search } = new URL(request.url())
    if (pathname === api || pathname.startsWith(`${api}/`)) {
      requests.push({ method: request.method(), path: pathname + search })
    }
  })
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page, rights)
  await page.addInitScript(language => {
    localStorage.setItem('GhaylStack.dashboard.lng', language)
    localStorage.setItem('GhaylStack.theme', 'light')
  }, locale)
  const capabilities = {
    manageRoots: rights.includes(hierarchy),
    manageHierarchy: rights.includes(hierarchy),
    manageMembers: rights.includes(members) || scopedMembers,
    manageGrants: rights.includes(grants),
  }
  await mockJsonResponse(page, `**${api}/capabilities**`, capabilities, get)
  await mockJsonResponse(page, `**${api}/types`, [team], get)
  await mockJsonResponse(page, `**${api}/units/tree`, [unit], get)
  await mockJsonResponse(page, `**${detail}`, unit, get)
  return requests
}

test('a direct visit without organization rights stops before any organization request', async ({ page }) => {
  const requests = await prepare(page, [])
  await page.goto(pagePath)
  await expect(page.getByText('You do not have access to this page.', { exact: true })).toBeVisible()
  expect(requests).toEqual([])
})

test('viewers can retain unit membership access while the grants route stays closed', async ({ page }) => {
  // Only View is tenant-wide. The unit permits membership access independently of grants.
  const requests = await prepare(page, [view], 'en-US', true)
  await page.goto(`${pagePath}/grants`)
  await expect(page.getByRole('alert')).toHaveText('You do not have access to this page.')
  await expect(page.getByRole('link', { name: 'Memberships' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Scoped permissions' })).toHaveCount(0)
  expect(requests.filter(({ path }) => /\/grants(?:[/?]|$)/.test(path))).toEqual([])
})

test('a hierarchy manager saves a bilingual root team with no parent', async ({ page }) => {
  await prepare(page, [view, hierarchy])
  const create = `**${api}/units`
  await mockJsonResponse(page, create, JSON.stringify('operations'), { method: 'POST' })
  await page.goto('/organizations')
  await page.getByRole('button', { name: 'Add unit' }).click()
  const form = page.getByRole('dialog', { name: 'Add unit' })
  const name = 'Field operations'
  const arabicName = 'العمليات الميدانية'
  await form.getByRole('textbox', { name: 'Name', exact: true }).fill(name)
  await form.getByRole('textbox', { name: 'Arabic name' }).fill(arabicName)
  await form.getByRole('textbox', { name: 'Code' }).fill('OPS')
  await form.getByRole('combobox', { name: 'Unit type' }).selectOption(team.id)
  const sent = page.waitForRequest(create)
  await form.getByRole('button', { name: 'Save' }).click()
  const request = await sent
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toStrictEqual({
    typeId: 'team', name, arabicName, code: 'OPS', parentId: null, description: null, sortOrder: 0,
  })
  await expect(form).toHaveCount(0)
})

const languages = [
  {
    locale: 'en-US', dir: 'ltr', title: unit.name, period: 'Effective period',
    grants: 'Revoke grant', memberships: 'End membership', cancel: 'Cancel',
  },
  {
    locale: 'ar-OM', dir: 'rtl', title: unit.arabicName, period: 'فترة السريان',
    grants: 'إلغاء المنح', memberships: 'إنهاء العضوية', cancel: 'إلغاء',
  },
] as const

type Collection = 'grants' | 'memberships'

function assignments(kind: Collection, now: number) {
  const hour = 3_600_000
  const week = 7 * 24 * hour
  const date = (offset: number) => new Date(now + offset).toISOString()
  const closure = kind === 'grants' ? 'revokedOnUtc' : 'endedOnUtc'
  const special = 'Permissions.Dispatch.Reconcile'
  const row = (key: string, expires: number | null, starts = -24 * hour) => ({
    id: `record-${key}`,
    userId: `user-${key}`,
    validFromUtc: date(starts),
    validUntilUtc: expires === null ? null : date(expires),
    [closure]: key === 'closed' ? date(-hour) : null,
    ...(kind === 'grants'
      ? { permission: key === 'edge' ? special : 'Permissions.Dispatch.View', includeDescendants: false }
      : { isPrimary: key === 'edge' }),
  })
  const edge = row('edge', week)
  const beyond = row('beyond', week + 1000)
  const expired = row('expired', 0)
  const scheduled = row('scheduled', null, 1000)
  const closed = row('closed', null)
  const near = row('near', 30 * hour)
  const ongoing = row('ongoing', null)
  // Put the week boundary before the nearer deadline to exercise the expiring sort.
  const all = [edge, beyond, expired, scheduled, closed, near, ongoing]
  return { all, edge, beyond, expired, scheduled, closed, near, ongoing, special, closure }
}

for (const language of languages) {
  for (const kind of ['grants', 'memberships'] as const) {
    test(`${language.locale} mobile ${kind} respect effective dates and keyboard confirmation`, async ({ page }) => {
      await page.setViewportSize({ width: 360, height: 812 })
      const now = Date.now()
      await page.clock.setFixedTime(now)
      const permission = kind === 'grants' ? grants : members
      const requests = await prepare(page, [view, permission], language.locale)
      const writes = () => requests.filter(request => request.method !== 'GET')
      const data = assignments(kind, now)
      const list = `${detail}/${kind}`
      const operation = kind === 'grants' ? 'revoke' : 'end'
      const target = `${list}/${data.near.id}/${operation}`
      let records = data.all
      await page.route(`**${list}`, route => {
        if (route.request().method() !== 'GET') return route.fallback()
        return route.fulfill({ json: records })
      })
      await page.route(`**${target}`, route => {
        if (route.request().method() !== 'POST') return route.fallback()
        records = records.map(record => record.id === data.near.id
          ? { ...record, [data.closure]: new Date(now).toISOString() }
          : record)
        return route.fulfill({ json: data.near.id })
      })

      await page.goto(`${pagePath}/${kind}`)
      const rows = page.getByRole('article')
      const search = page.getByRole('searchbox')
      const period = page.getByRole('combobox', { name: language.period })
      const showOnly = async (expected: { userId: string }[]) => {
        await expect(rows).toHaveCount(expected.length)
        for (const { userId } of expected) {
          await expect(rows.filter({ hasText: userId })).toHaveCount(1)
        }
      }
      await showOnly(data.all)
      if (kind === 'grants') {
        await search.fill(data.special)
        await showOnly([data.edge])
        await search.clear()
      }
      await period.selectOption('current')
      await showOnly([data.edge, data.beyond, data.near, data.ongoing])
      for (const status of ['expired', 'scheduled', 'closed'] as const) {
        await period.selectOption(status)
        await showOnly([data[status]])
        const actions = rows.getByRole('button')
        if (status === 'scheduled') {
          await expect(actions).toHaveCount(1)
          await expect(actions).toHaveAccessibleName(language[kind])
        } else {
          await expect(actions, `Row actions in the ${status} view`).toHaveCount(0)
        }
      }
      await period.selectOption('expiring')
      await expect(rows).toHaveCount(2)
      await expect(rows).toContainText([data.near.userId, data.edge.userId])
      await search.fill('missing-assignment')
      await expect(rows).toHaveCount(0)
      await search.fill(data.near.userId)
      await showOnly([data.near])
      const overflow = await page.evaluate(() => {
        const root = document.documentElement
        return root.scrollWidth - root.clientWidth
      })
      expect(overflow).toBeLessThanOrEqual(0)

      const action = language[kind]
      const trigger = rows.getByRole('button', { name: action, exact: true })
      const dialog = page.getByRole('dialog', { name: action })
      await trigger.focus()
      await page.keyboard.press('Enter')
      await expect(dialog).toBeVisible()
      await expect(dialog).toContainText(data.near.userId)
      await expect(dialog).toContainText(language.title)
      await expect(dialog.getByRole('button', { name: language.cancel, exact: true })).toBeFocused()
      await page.keyboard.press('Escape')
      await expect(dialog).toHaveCount(0)
      await expect(trigger).toBeFocused()
      expect(writes()).toEqual([])

      await page.keyboard.press('Enter')
      await expect(dialog).toBeVisible()
      await page.keyboard.press('Tab')
      await expect(dialog.getByRole('button', { name: action, exact: true })).toBeFocused()
      await page.keyboard.press('Enter')
      await expect(dialog).toHaveCount(0)
      await expect(search).toHaveValue(data.near.userId)
      await expect(period).toHaveValue('expiring')
      await expect(rows).toHaveCount(0)
      // A closed record leaves the expiring view and remains available in history.
      await period.selectOption('closed')
      await showOnly([data.near])
      await expect(rows.getByRole('button')).toHaveCount(0)
      expect(writes()).toEqual([{ method: 'POST', path: target }])
    })
  }

  test(`${language.locale} read-only unit navigation preserves tenant color and writing direction`, async ({ page }) => {
    await prepare(page, [view, viewTheme], language.locale)
    await mockJsonResponse(page, '**/api/v1/tenants/theme', {
      ...THEME,
      isDefault: false,
      lightPalette: { ...THEME.lightPalette, primary: '#456754' },
    }, get)
    await page.goto('/organizations')
    const root = page.locator('html')
    await expect(root).toHaveAttribute('dir', language.dir)
    await expect.poll(() => root.evaluate(node => getComputedStyle(node).getPropertyValue('--primary').trim()))
      .toBe('#456754')
    await page.getByRole('link', { name: language.title, exact: true }).click()
    await expect(page.getByRole('heading', { name: language.title, level: 1 })).toBeVisible()
    await expect(page.getByRole('link', { name: /Scoped permissions|الصلاحيات المقيّدة/ })).toHaveCount(0)
    await expect(page.getByRole('button', { name: /Edit|تعديل|تحرير/ })).toHaveCount(0)
    await expect(page.getByRole('link', { name: /Edit|تعديل|تحرير/ })).toHaveCount(0)
  })
}
