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

export const ACCESS_KEY = 'GhaylStack.dashboard.accessToken'
export const REFRESH_KEY = 'GhaylStack.dashboard.refreshToken'
export const TENANT_KEY = 'GhaylStack.dashboard.tenant'

export const TEST_USER: SeededUser = {
  sub: 'u-test-1',
  tenant: 'acme',
  email: 'alice@acme.com',
  firstName: 'Alice',
  lastName: 'Nguyen',
  permissions: [],
}

export type ImpersonationActor = {
  userId: string
  tenant: string
  name: string
}

export const IMPERSONATED_USER: SeededUser = {
  sub: 'u-impersonated-1',
  tenant: 'acme',
  email: 'dan@acme.com',
  firstName: 'Dan',
  lastName: 'Mueller',
  permissions: [],
}

export const OPERATOR_ACTOR: ImpersonationActor = {
  userId: 'op-root-1',
  tenant: 'root',
  name: 'Root Operator',
}

export function seedAuthedSession(page: Page, user: SeededUser): Promise<void> {
  return initialize(page, user)
}

export function seedImpersonationSession(
  page: Page,
  user: SeededUser,
  actor: ImpersonationActor,
): Promise<void> {
  return initialize(page, user, actor)
}

async function initialize(page: Page, user: SeededUser, actor?: ImpersonationActor): Promise<void> {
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
    ...(actor && {
      act_sub: actor.userId,
      act_tenant: actor.tenant,
      act_name: actor.name,
    }),
  })

  // The init script runs in the page, so pass the keys with their serialized values.
  const entries: [string, string | null][] = [
    [ACCESS_KEY, token],
    [TENANT_KEY, user.tenant],
    [REFRESH_KEY, actor ? null : 'dashboard-test-only'],
  ]
  await page.addInitScript(values => {
    for (const [key, value] of values) {
      if (value === null) localStorage.removeItem(key)
      else localStorage.setItem(key, value)
    }
  }, entries)
}
