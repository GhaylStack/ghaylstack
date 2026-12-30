import { expect, test, type Page } from '@playwright/test'
import {
  ACCESS_KEY,
  IMPERSONATED_USER,
  OPERATOR_ACTOR,
  TEST_USER,
  seedAuthedSession,
  seedImpersonationSession,
} from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const profilePath = '/api/v1/identity/profile'
const refreshPath = '/api/v1/identity/token/refresh'
const original = { firstName: 'Lina', lastName: 'Samir' }
const firstTag = '"profile-31"'
const nextTag = '"profile-32"'

type Options = {
  actor?: boolean
  phone?: string | null
  holdRead?: Promise<void>
  failSave?: boolean
  rejectRefresh?: boolean
  form?: boolean
}

async function session(page: Page, options: Options = {}) {
  if (options.actor) {
    await seedImpersonationSession(page, IMPERSONATED_USER, OPERATOR_ACTOR)
  } else {
    await seedAuthedSession(page, TEST_USER)
  }
  await installShellMocks(page)
  await page.addInitScript(() => localStorage.setItem('GhaylStack.dashboard.lng', 'en-US'))

  const subject = IMPERSONATED_USER
  const identity = options.actor
    ? { id: subject.sub, email: subject.email, firstName: subject.firstName, lastName: subject.lastName }
    : original
  let profile = {
    ...DEFAULT_PROFILE,
    ...identity,
    locale: 'en-US',
    phoneNumber: options.phone === undefined ? '' : options.phone,
  }
  const reads: string[] = []
  const writes: { body: Record<string, unknown>, tag: string }[] = []
  const refresh: { language: string, method: string }[] = []
  let etag = firstTag
  let completedReads = 0
  await page.route('**' + profilePath, async route => {
    const request = route.request()
    if (request.method() === 'GET') {
      reads.push(etag)
      await options.holdRead
      await route.fulfill({
        json: profile,
        headers: { ETag: etag, 'Access-Control-Expose-Headers': 'ETag' },
      })
      completedReads++
      return
    }
    if (request.method() !== 'PUT') return route.fallback()
    const tag = request.headers()['if-match']
    const body = request.postDataJSON()
    writes.push({ body, tag })
    if (options.failSave) return route.fulfill({ status: 500, json: { title: 'Save failed' } })
    if (tag !== etag) return route.fulfill({ status: 412, json: { title: 'Stale version' } })

    const firstSave = writes.length === 1
    profile = { ...profile, ...body }
    // The form must learn both the new name and tag from the reread.
    if (firstSave && options.form) profile.lastName = 'Mansour'
    etag = firstSave ? nextTag : '"profile-33"'
    return route.fulfill({ status: 204 })
  })
  await page.route('**' + refreshPath, route => {
    const request = route.request()
    refresh.push({ language: request.headers()['accept-language'], method: request.method() })
    if (options.rejectRefresh) return route.fulfill({ status: 401, json: { title: 'Expired' } })
    return route.fallback()
  })
  await page.goto(options.form ? '/settings/profile' : '/')
  return { reads, writes, refresh, completedReads: () => completedReads }
}

async function openEnglish(page: Page) {
  await page.getByRole('button', { name: 'Open profile menu', exact: true }).click()
  const menu = page.getByRole('menu')
  await expect(menu.getByText('Language', { exact: true })).toBeVisible()
  return menu.getByRole('menuitem', { name: 'العربية (عُمان)', exact: true })
}

async function chooseArabic(page: Page) {
  const option = await openEnglish(page)
  await option.click()
  await expect(page.getByRole('menu').getByText('اللغة', { exact: true })).toBeVisible()
}

test('switching preserves both names and refreshes in Arabic', async ({ page }) => {
  const { writes, refresh } = await session(page)
  await chooseArabic(page)
  await expect.poll(() => writes[0]?.body).toMatchObject({ ...original, locale: 'ar-OM' })
  await expect.poll(() => refresh[0]).toEqual({ method: 'POST', language: 'ar-OM' })
})

test('selection during the first profile read still saves the eventual names', async ({ page }) => {
  let release!: () => void
  const holdRead = new Promise<void>(resolve => { release = resolve })
  const { reads, writes, completedReads } = await session(page, { holdRead })
  try {
    await expect.poll(() => reads.length).toBeGreaterThan(0)
    const option = await openEnglish(page)
    expect(completedReads()).toBe(0)
    await option.click()
    expect(completedReads()).toBe(0)
  } finally {
    release()
  }
  await expect.poll(() => writes[0]?.body).toMatchObject({ ...original, locale: 'ar-OM' })
})

for (const phone of [null, '', '+1 202 555 0143']) {
  test('the Arabic save preserves phoneNumber ' + JSON.stringify(phone), async ({ page }) => {
    const { writes } = await session(page, { phone })
    await chooseArabic(page)
    await expect.poll(() => writes[0]?.body).toMatchObject({ locale: 'ar-OM', phoneNumber: phone })
  })
}

test('a single conditional language save invalidates the cached profile', async ({ page }) => {
  const { reads, writes } = await session(page)
  await chooseArabic(page)
  await expect.poll(() => reads).toContain(nextTag)
  expect(reads[0]).toBe(firstTag)
  expect(writes).toHaveLength(1)
  expect(writes[0].tag).toBe(reads[0])
  expect(writes[0].body.locale).toBe('ar-OM')
})

test('an open edit form submits the version fetched after a locale change', async ({ page }) => {
  const { writes, reads } = await session(page, { form: true })
  await expect(page.getByRole('textbox', { name: 'First name', exact: true })).toHaveValue(original.firstName)
  await chooseArabic(page)
  await expect.poll(() => reads).toContain(nextTag)
  expect(writes).toHaveLength(1)
  expect(writes[0]).toMatchObject({ tag: firstTag, body: { locale: 'ar-OM' } })
  await page.keyboard.press('Escape')
  await expect(page.getByRole('menu')).toBeHidden()
  const family = page.getByRole('textbox', { name: 'اسم العائلة', exact: true })
  await expect(family).toHaveValue('Mansour')
  await family.fill('Mansouri')
  const result = page.waitForResponse(response =>
    response.url().endsWith(profilePath) && response.request().method() === 'PUT',
  )
  await page.getByRole('button', { name: 'حفظ التغييرات', exact: true }).click()
  expect((await result).status()).toBe(204)
  await expect.poll(() => reads).toContain('"profile-33"')
  expect(writes).toHaveLength(2)
  expect(writes[1]).toMatchObject({ tag: nextTag, body: { lastName: 'Mansouri' } })
  await expect(page.getByText('تغير الملف الشخصي في مكان آخر')).toHaveCount(0)
})

test('an impersonated user switches the menu locally', async ({ page }) => {
  const { writes, refresh } = await session(page, { actor: true })
  await chooseArabic(page)
  await expect(page.getByRole('link', { name: 'نظرة عامة', exact: true })).toBeVisible()
  expect(writes).toHaveLength(0)
  expect(refresh).toHaveLength(0)
})

test('an unsuccessful renewal leaves the Arabic session intact', async ({ page }) => {
  const { refresh } = await session(page, { rejectRefresh: true })
  const denied = page.waitForResponse(response => response.url().endsWith(refreshPath))
  await chooseArabic(page)
  const response = await denied
  expect(response.status()).toBe(401)
  await response.finished()
  expect(refresh[0].method).toBe('POST')
  await expect(page.getByRole('menu').getByText('اللغة', { exact: true })).toBeVisible()
  await expect(page).not.toHaveURL(/\/login(?:[/?#]|$)/)
  expect(await page.evaluate(key => !!localStorage.getItem(key), ACCESS_KEY)).toBe(true)
})

test('a failed profile write reports the issue in the newly selected language', async ({ page }) => {
  const { writes } = await session(page, { failSave: true })
  await chooseArabic(page)
  await expect(page.getByText('لم يتم حفظ اللغة', { exact: true })).toBeVisible()
  await expect(page.getByRole('menu').getByText('اللغة', { exact: true })).toBeVisible()
  expect(writes[0].body.locale).toBe('ar-OM')
})
