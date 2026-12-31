import { expect, test, type Page, type Request } from '@playwright/test'

import arCommon from '../../src/locales/ar-OM/common.json' with { type: 'json' }
import arPalette from '../../src/locales/ar-OM/commandPalette.json' with { type: 'json' }
import enCatalog from '../../src/locales/en-US/catalog.json' with { type: 'json' }
import enCommon from '../../src/locales/en-US/common.json' with { type: 'json' }
import enPalette from '../../src/locales/en-US/commandPalette.json' with { type: 'json' }
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks, paged } from '../helpers/shell-mocks'

const languages = {
  'en-US': { common: enCommon, palette: enPalette, direction: 'ltr' },
  'ar-OM': { common: arCommon, palette: arPalette, direction: 'rtl' },
}
const view = 'Permissions.Catalog.Brands.View'
const create = 'Permissions.Catalog.Brands.Create'

async function dashboard(page: Page, locale: keyof typeof languages = 'en-US', grants: string[] = []) {
  await seedAuthedSession(page, TEST_USER)
  await installShellMocks(page)
  if (grants.includes(view)) await mockJsonResponse(page, '**/api/v1/catalog/brands*', paged([]))
  const permissions = '**/api/v1/identity/permissions'
  await mockJsonResponse(page, permissions, grants)
  await mockJsonResponse(page, '**/api/v1/identity/profile', { ...DEFAULT_PROFILE, locale })
  const loaded = page.waitForResponse(permissions)
  await page.goto(`/?culture=${locale}`)
  expect((await loaded).ok()).toBe(true)

  const { common, palette } = languages[locale]
  const opener = page.getByRole('button', { name: common['commandPalette.open'], exact: true })
  const dialog = page.getByRole('dialog', { name: palette['ui.srTitle'], exact: true })
  const input = dialog.getByRole('combobox')
  const options = dialog.getByRole('option')
  // A command's accessible name can include its hint after the label.
  const option = (label: string) => dialog.getByRole('option', { name: label })
  const closed = () => expect(dialog).toHaveCount(0)
  async function opened() {
    await expect(dialog).toHaveCount(1)
    await expect(input).toBeFocused()
  }
  await expect(opener).toBeVisible()
  await closed()
  return { opener, dialog, input, options, option, opened, closed }
}

type Stroke = Pick<KeyboardEventInit,
  'key' | 'code' | 'ctrlKey' | 'metaKey' | 'altKey' | 'shiftKey' | 'repeat' | 'isComposing'
> & {
  type?: 'keydown' | 'keyup'
  target?: 'body' | 'focused' | 'window'
  canceled?: boolean
  stopped?: boolean
  count?: number
}

async function controlK(page: Page, action: 'press' | 'hold' | 'repeat' = 'press') {
  if (action !== 'repeat') await page.keyboard.down('Control')
  // Capture before bubbling, then inspect the same real event after dispatch.
  const captured = await page.evaluateHandle(() => {
    const keys: KeyboardEvent[] = []
    window.addEventListener('keydown', (e) => keys.push(e), { capture: true, once: true })
    return keys
  })
  await page.keyboard.down('k')
  expect(await captured.evaluate(([e]) => [e?.repeat, e?.defaultPrevented])).toEqual([
    action === 'repeat', true,
  ])
  await captured.dispose()
  if (action === 'press') {
    await page.keyboard.up('k')
    await page.keyboard.up('Control')
  }
}

function send(page: Page, stroke: Stroke) {
  return page.evaluate(({ type = 'keydown', target, canceled, stopped, count = 1, ...init }) => {
    const receiver: EventTarget = target === 'window' ? window
      : target === 'focused' && document.activeElement ? document.activeElement : document.body
    return Array.from({ length: count }, () => {
      const event = new KeyboardEvent(type, {
        key: 'k', code: 'KeyK', ...init, bubbles: true, cancelable: true,
      })
      if (stopped) receiver.addEventListener(type, (e) => e.stopPropagation(), { once: true })
      if (canceled) event.preventDefault()
      receiver.dispatchEvent(event)
      return event.defaultPrevented
    })
  }, stroke)
}

// For unchanged-state assertions, give queued rendering and modal exits a chance to finish.
async function settle(page: Page) {
  await page.evaluate(async () => {
    const frame = () => new Promise<void>((done) => requestAnimationFrame(() => done()))
    await frame()
    await frame()
    const exits = document.getAnimations().filter((a) =>
      a.playState === 'running' && a.effect instanceof KeyframeEffect &&
      a.effect.target?.matches('[role="dialog"]') && a.effect.getComputedTiming().iterations === 1)
    await Promise.allSettled(exits.map((a) => a.finished))
  })
}

for (const locale of ['en-US', 'ar-OM'] as const) {
  test(`${locale} top bar opens a named modal and returns focus on dismissal`, async ({ page }) => {
    const narrow = locale === 'ar-OM'
    const { common, palette, direction } = languages[locale]
    await page.setViewportSize(narrow ? { width: 390, height: 844 } : { width: 1280, height: 800 })
    const p = await dashboard(page, locale)
    const root = page.locator('html')
    await expect(root).toHaveAttribute('lang', narrow ? /^ar(-OM)?$/i : /^en(-US)?$/i)
    await expect(root).toHaveCSS('direction', direction)
    await p.opener.focus()
    await page.keyboard.press('Enter')
    await p.opened()
    await expect(p.dialog).toHaveAccessibleDescription(palette['ui.srDescription'])
    await expect(p.dialog).toHaveCSS('direction', direction)
    await expect(p.input).toHaveAccessibleName(/\S/)
    await expect(p.input).toHaveAttribute('placeholder', palette['ui.searchPlaceholder'])
    await expect(p.dialog.getByRole('listbox')).toBeVisible()
    await expect(p.options.first()).toBeVisible()
    await page.keyboard.press('Tab')
    expect(await p.dialog.evaluate((d) => d.contains(document.activeElement))).toBe(true)
    await page.keyboard.press('Escape')
    await p.closed()
    await expect(p.opener).toBeFocused()

    if (narrow) {
      await controlK(page)
      await p.opened()
      await settle(page)
      expect(await p.dialog.evaluate((d) => {
        const { left, right } = d.getBoundingClientRect()
        return left >= 0 && right <= document.documentElement.clientWidth
      })).toBe(true)
      await p.input.fill(palette['account.appearance.label'])
      await expect(p.option(palette['account.appearance.label'])).toBeVisible()
      await expect(p.option(palette['session.logout.label'])).toHaveCount(0)
    } else {
      await p.opener.click()
      await p.opened()
    }
    await p.input.fill('zzz-no-command-9587')
    const results = p.dialog.getByRole('listbox')
    await expect(p.options).toHaveCount(0)
    await expect(results.getByText(palette['ui.emptyTitle'], { exact: true })).toBeVisible()
    // Filtered group headings stay in the DOM but are hidden from the user.
    await expect(results).toHaveText(palette['ui.emptyTitle'], { useInnerText: true })
    await p.input.clear()
    await expect(p.option(palette['session.logout.label'])).toBeVisible()
    await expect(results.getByText(palette['ui.emptyTitle'], { exact: true })).toHaveCount(0)
    await p.dialog.getByRole('button', { name: common.close, exact: true }).click()
    await p.closed()
    await expect(p.opener).toBeFocused()
  })
}

test('Control+K toggles while editing and each modified shortcut acts once', async ({ page }) => {
  const p = await dashboard(page)
  await controlK(page)
  await p.opened()
  await page.keyboard.type('appea')
  await expect(p.input).toHaveValue('appea')
  await controlK(page)
  await p.closed()
  expect(await send(page, { metaKey: true })).toEqual([true])
  await p.opened()
  await expect(p.input).toHaveValue('')
  await p.input.fill('search')
  expect(await send(page, { ctrlKey: true, target: 'focused', canceled: true })).toEqual([true])
  await p.closed()
  expect(await send(page, { ctrlKey: true, key: 'K', shiftKey: true })).toEqual([true])
  await p.opened()
  expect(await send(page, { ctrlKey: true, metaKey: true })).toEqual([true])
  await p.closed()
  expect(await send(page, { metaKey: true, altKey: true })).toEqual([true])
  await p.opened()
})

test('only a matching keydown reaching the window toggles the palette', async ({ page }) => {
  const p = await dashboard(page)
  const ctrl = { ctrlKey: true }
  expect(await send(page, { ...ctrl, target: 'window' })).toEqual([true])
  await p.opened()
  expect(await send(page, { ...ctrl, isComposing: true })).toEqual([true])
  await p.closed()
  const ignored: Stroke[] = [
    {}, { key: 'K', shiftKey: true }, { altKey: true }, { ...ctrl, key: 'j', code: 'KeyJ' },
    { ...ctrl, type: 'keyup' }, { ...ctrl, key: 'ن', code: 'KeyK' }, { ...ctrl, stopped: true },
  ]
  for (const stroke of ignored) {
    await test.step(`Ignore ${JSON.stringify(stroke)}`, async () => {
      expect(await send(page, stroke)).toEqual([false])
      await settle(page)
      await p.closed()
    })
  }
  expect(await send(page, { ...ctrl, canceled: true })).toEqual([true])
  await p.opened()
})

test('a held K toggles on repeat and synchronous bursts preserve parity', async ({ page }) => {
  const p = await dashboard(page)
  const chord = { ctrlKey: true }
  await controlK(page, 'hold')
  await p.opened()
  await controlK(page, 'repeat')
  await p.closed()
  await page.keyboard.up('k')
  await page.keyboard.up('Control')
  await settle(page)
  await p.closed()
  for (const repeat of [false, true]) {
    expect(await send(page, { ...chord, type: 'keyup', repeat })).toEqual([false])
    await settle(page)
    await p.closed()
  }
  expect(await send(page, chord)).toEqual([true])
  await p.opened()
  expect(await send(page, { ...chord, count: 2 })).toEqual([true, true])
  await settle(page)
  await p.opened()
  expect(await send(page, { ...chord, count: 3 })).toEqual([true, true, true])
  await p.closed()
})

test('a second open stays pending and late translations cannot undo dismissal', async ({ page }) => {
  const catalog = (url: URL) => url.pathname.endsWith('/locales/en-US/commandPalette.json')
  let requested = false
  let settled = false
  let viewRequested = false
  let release!: () => void
  const gate = new Promise<void>((resolve) => { release = resolve })
  page.on('request', (request) => {
    const url = new URL(request.url())
    if (catalog(url)) requested = true
    if (url.pathname.endsWith('/command-palette-dialog.tsx')) viewRequested = true
  })
  const completed = (request: Request) => {
    if (catalog(new URL(request.url()))) settled = true
  }
  page.on('requestfinished', completed)
  page.on('requestfailed', completed)
  await page.route(catalog, async (route) => {
    await gate
    await route.continue()
  })
  const label = enCommon['list.loading']
  const loading = page.getByRole('status', { name: label, exact: true })
    .or(page.getByRole('status').filter({ hasText: label }))
  const dialogs = page.getByRole('dialog')
  try {
    const p = await dashboard(page)
    await expect(loading).toHaveCount(0)
    expect({ requested, viewRequested }).toEqual({ requested: false, viewRequested: false })
    await p.opener.click()
    await expect.poll(() => requested).toBe(true)
    await expect(loading).toBeVisible()
    await expect(dialogs).toHaveCount(0)
    expect(viewRequested).toBe(false)
    await p.opener.click()
    await settle(page)
    await expect(loading).toBeVisible()
    await expect(dialogs).toHaveCount(0)
    expect(viewRequested).toBe(false)
    expect(await send(page, { ctrlKey: true })).toEqual([true])
    await expect(loading).toHaveCount(0)
    await p.closed()
    release()
    await expect.poll(() => settled).toBe(true)
    await settle(page)
    await expect(dialogs).toHaveCount(0)
    await p.opener.click()
    await p.opened()
    expect(viewRequested).toBe(true)
    await expect(p.input).toHaveAttribute('placeholder', enPalette['ui.searchPlaceholder'])
    await expect(p.option(enPalette['account.appearance.label'])).toBeVisible()
  } finally {
    release()
  }
})

test('search navigates, arrows wrap and a pointer applies dark mode in place', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' })
  const p = await dashboard(page)
  const root = page.locator('html')
  await p.opener.click()
  await p.opened()
  await p.input.fill('  pPeArAnC  ')
  await expect(p.options).toHaveCount(1)
  await expect(p.option(enPalette['account.appearance.label'])).toHaveAttribute('aria-selected', 'true')
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL((url) => url.pathname === '/settings/appearance')
  await p.closed()
  await controlK(page)
  await p.opened()
  await expect(p.input).toHaveValue('')
  await expect(p.options.first()).toHaveAttribute('aria-selected', 'true')
  for (const [key, index] of [['ArrowDown', 1], ['ArrowUp', 0], ['ArrowUp', -1], ['ArrowDown', 0]] as const) {
    await page.keyboard.press(key)
    await expect(p.options.nth(index)).toHaveAttribute('aria-selected', 'true')
    await expect(p.dialog.getByRole('option', { selected: true })).toHaveCount(1)
  }
  const before = page.url()
  await expect(root).not.toHaveClass(/\bdark\b/)
  await p.option(enPalette['theme.dark']).click()
  await expect(root).toHaveClass(/\bdark\b/)
  await p.closed()
  await expect(page).toHaveURL(before)
})

for (const grants of [[], [create], [view], [view, create]]) {
  test(`brand commands with ${grants.join(' + ') || 'no grants'}`, async ({ page }) => {
    const p = await dashboard(page, 'en-US', grants)
    await p.opener.click()
    await p.opened()
    await expect(p.input).toHaveValue('')
    await expect(p.option(enPalette['account.appearance.label'])).toBeVisible()
    const browse = p.option(enPalette['nav.brands.label'])
    const add = p.option(enPalette['create.brand.label'])
    const canView = grants.includes(view)
    const canCreate = canView && grants.includes(create)
    await expect(browse).toHaveCount(Number(canView))
    await expect(add).toHaveCount(Number(canCreate))
    if (!canView) return
    if (canCreate) {
      await add.click()
      await expect(page).toHaveURL(/\/catalog\/brands\?create=1$/)
      const editor = page.getByRole('dialog', { name: enCatalog['brandEditor.addTitle'], exact: true })
      await expect(editor).toBeVisible()
    } else {
      await browse.click()
      await expect(page).toHaveURL(/\/catalog\/brands$/)
    }
    await p.closed()
  })
}

test('cancel retains the shell and same-document logout removes its shortcut', async ({ page }) => {
  const p = await dashboard(page)
  const original = await page.evaluateHandle(() => document)
  const home = page.url()
  const title = { name: enCommon['signOut.title'], exact: true }
  const confirmation = page.getByRole('dialog', title)
  async function requestLogout() {
    await p.opener.click()
    await p.opened()
    await p.option(enPalette['session.logout.label']).click()
    await p.closed()
    await expect(confirmation).toHaveCount(1)
    await expect(confirmation).toBeVisible()
    await expect(page).toHaveURL(home)
  }
  await requestLogout()
  await confirmation.getByRole('button', { name: enCommon['signOut.cancel'], exact: true }).click()
  await expect(confirmation).toHaveCount(0)
  await expect(p.opener).toBeVisible()
  await requestLogout()
  await confirmation.getByRole('button', { name: enCommon['signOut.confirm'], exact: true }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/login')
  await expect(confirmation).toHaveCount(0)
  await expect(p.opener).toHaveCount(0)
  expect(await original.evaluate((doc) => doc === document)).toBe(true)
  expect(await send(page, { target: 'window', ctrlKey: true })).toEqual([false])
  await settle(page)
  await p.closed()
})
