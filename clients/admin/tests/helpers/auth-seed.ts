import { Buffer } from 'node:buffer'
import type { Page } from '@playwright/test'

export type SeededUser = {
  sub: string
  email: string
  firstName: string
  lastName: string
  tenant: string
  permissions?: string[]
}

// Only the payload is useful to the UI. The algorithm and signature are fictitious.
export function fakeJwt(payload: Record<string, unknown>): string {
  const encode = (value: object) => Buffer.from(JSON.stringify(value), 'utf8').toString('base64url')
  return [encode({ typ: 'JWT', alg: 'fixture' }), encode(payload), 'test'].join('.')
}

export const TEST_USER: SeededUser = {
  sub: 'u-test-1',
  tenant: 'root',
  email: 'admin@root.com',
  firstName: 'Root',
  lastName: 'Admin',
  permissions: [],
}

export async function seedAuthedSession(page: Page, user: SeededUser): Promise<void> {
  const iat = Math.floor(Date.now() / 1000)
  const permissions = user.permissions ?? []
  const token = fakeJwt({
    sub: user.sub,
    tenant: user.tenant,
    email: user.email,
    given_name: user.firstName,
    family_name: user.lastName,
    name: `${user.firstName} ${user.lastName}`.trim(),
    permissions,
    iat,
    exp: iat + 3600,
  })

  await page.addInitScript(({ token, tenant, permissions }) => {
    localStorage.setItem('GhaylStack.admin.accessToken', token)
    localStorage.setItem('GhaylStack.admin.refreshToken', 'admin-test-only')
    localStorage.setItem('GhaylStack.admin.tenant', tenant)
    localStorage.setItem('GhaylStack.admin.permissions', JSON.stringify(permissions))
  }, { token, tenant: user.tenant, permissions })
}
