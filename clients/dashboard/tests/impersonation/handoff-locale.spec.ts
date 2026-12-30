import { expect, test, type Page } from '@playwright/test'
import { fakeJwt, IMPERSONATED_USER, OPERATOR_ACTOR } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

async function handoff(page: Page, locale?: string) {
  await installShellMocks(page)
  const languages: (string | undefined)[] = []
  page.on('request', request => {
    if (new URL(request.url()).pathname.startsWith('/api/v1/')) {
      languages.push(request.headers()['accept-language'])
    }
  })
  const { sub, email, firstName, lastName, tenant } = IMPERSONATED_USER
  const iat = Math.floor(Date.now() / 1000)
  const exp = iat + 600
  const marker = fakeJwt({
    sub,
    email,
    name: `${firstName} ${lastName}`,
    tenant,
    act_sub: OPERATOR_ACTOR.userId,
    act_tenant: OPERATOR_ACTOR.tenant,
    act_name: OPERATOR_ACTOR.name,
    permissions: [],
    iat,
    exp,
  })
  const params = new URLSearchParams({
    tenant,
    token: marker,
    expiresAt: new Date(exp * 1000).toISOString(),
  })
  if (locale !== undefined) params.set('locale', locale)
  await page.goto('/#impersonate?' + params.toString())
  return async (expected: string) => {
    await expect.poll(() => languages.length).toBeGreaterThan(0)
    expect([...new Set(languages)]).toEqual([expected])

    // Failure messages should never include the original handoff URL or the marker.
    const result = new URL(page.url())
    expect(result.hash.length, 'handoff fragment length').toBe(0)
    expect(result.href.includes(marker), 'handoff marker retained in URL').toBe(false)
  }
}

async function openEnglishMenu(page: Page) {
  const name = 'Open profile menu'
  await page.getByRole('button', { name, exact: true }).click()
  const menu = page.getByRole('menu', { name, exact: true })
  await expect(menu.getByText('Language', { exact: true })).toBeVisible()
}

test('Arabic handoff sets the profile menu and request language and clears the fragment', async ({ page }) => {
  const checkHandoff = await handoff(page, 'ar-OM')
  const name = 'فتح قائمة الملف الشخصي'
  const profile = page.getByRole('button', { name, exact: true })
  await expect(profile).toBeVisible()
  const english = page.getByRole('button', {
    name: 'Open profile menu', exact: true, includeHidden: true,
  })
  await expect(english).toHaveCount(0)
  await profile.click()
  const menu = page.getByRole('menu', { name, exact: true })
  await expect(menu.getByText('اللغة', { exact: true })).toBeVisible()
  await checkHandoff('ar-OM')
})

test('unsupported handoff locale falls back to English in both the menu and requests', async ({ page }) => {
  const checkHandoff = await handoff(page, 'pt-BR')
  await openEnglishMenu(page)
  await checkHandoff('en-US')
})

test('a handoff without a locale uses English from the first request', async ({ page }) => {
  const checkHandoff = await handoff(page)
  await openEnglishMenu(page)
  await checkHandoff('en-US')
})
