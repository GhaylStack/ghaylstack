import { Buffer } from 'node:buffer'
import type { Page, Request } from '@playwright/test'
import { mockJsonResponse } from './api-mocks'
import { fakeJwt, TEST_USER } from './auth-seed'

type PageMetadata = {
  pageNumber: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export function paged<T>(items: T[], overrides: Partial<PageMetadata> = {}) {
  const {
    pageNumber = 1,
    pageSize = 20,
    totalCount = items.length,
    totalPages = Math.max(1, Math.ceil(totalCount / pageSize)),
  } = overrides
  return {
    items,
    pageNumber,
    pageSize,
    totalCount,
    totalPages,
    hasPrevious: pageNumber > 1,
    hasNext: pageNumber < totalPages,
  }
}

export const DEFAULT_PROFILE = Object.freeze({
  id: TEST_USER.sub,
  userName: 'alice',
  email: TEST_USER.email,
  firstName: TEST_USER.firstName,
  lastName: TEST_USER.lastName,
  phoneNumber: '',
  imageUrl: null,
  isActive: true,
  emailConfirmed: true,
  twoFactorEnabled: false,
})

export const SHELL_PERMISSIONS = Object.freeze([
  'Permissions.Billing.View',
  'Permissions.Chat.Channels.View',
  'Permissions.Notifications.Inbox.View',
])

const dayMs = 24 * 60 * 60 * 1000

function tenantStatus(now: number) {
  return {
    id: TEST_USER.tenant,
    name: 'Acme Corp',
    adminEmail: 'admin@acme.com',
    plan: 'Scale',
    isActive: true,
    expiryState: 'Active',
    validUpto: new Date(now + 365 * dayMs).toISOString(),
    graceEndsUtc: new Date(now + 372 * dayMs).toISOString(),
    hasConnectionString: false,
    issuer: null,
  }
}

// The test double reads only the synthetic access fixture in the POST body.
function readClaims(request: Request): object | undefined {
  try {
    const body: unknown = request.postDataJSON()
    if (!body || typeof body !== 'object' || !('token' in body) || typeof body.token !== 'string') {
      return undefined
    }
    const parts = body.token.split('.')
    if (parts.length !== 3 || !parts[1] || !/^[\w-]+$/.test(parts[1])) return undefined

    const claims: unknown = JSON.parse(Buffer.from(parts[1], 'base64url').toString('utf8'))
    if (claims && typeof claims === 'object' && !Array.isArray(claims)) return claims
  } catch {
    // Malformed JSON or an unreadable payload uses the same fixture as an absent token.
  }
  return undefined
}

function renewal(request: Request) {
  const claims = readClaims(request) ?? {
    sub: TEST_USER.sub,
    email: TEST_USER.email,
    given_name: TEST_USER.firstName,
    family_name: TEST_USER.lastName,
    name: `${TEST_USER.firstName} ${TEST_USER.lastName}`.trim(),
    tenant: TEST_USER.tenant,
    permissions: [],
  }
  const now = Date.now()
  const iat = Math.floor(now / 1000)
  return {
    token: fakeJwt({ ...claims, iat, exp: iat + 3600 }),
    refreshToken: 'dashboard-renewal-test-only',
    refreshTokenExpiryTime: new Date(now + dayMs).toISOString(),
  }
}

export async function installShellMocks(page: Page, extra: readonly string[] = []): Promise<void> {
  // Playwright visits the newest route first. Keep the diagnostic behind every specific mock.
  await page.route('**/api/v1/**', route => {
    const request = route.request()
    const detail = `${request.method()} ${request.url()}`
    const title = 'Unexpected mocked request'
    console.warn(title, detail)
    return route.fulfill({
      status: 501,
      contentType: 'application/problem+json',
      body: JSON.stringify({ type: 'about:blank', status: 501, title, detail }),
    })
  })

  await mockJsonResponse(page, '**/api/v1/identity/profile', DEFAULT_PROFILE)
  await mockJsonResponse(page, '**/api/v1/identity/permissions', [...SHELL_PERMISSIONS, ...extra])
  await mockJsonResponse(page, '**/api/v1/notifications**', [])
  await mockJsonResponse(page, '**/api/v1/notifications/unread-count**', 0)
  await mockJsonResponse(page, '**/api/v1/billing/subscriptions/me**', null)
  await mockJsonResponse(page, '**/api/v1/billing/usage**', [])
  await mockJsonResponse(page, '**/api/v1/chat/channels**', [])
  await mockJsonResponse(page, '**/api/v1/tenants/me/status**', tenantStatus(Date.now()))

  await page.route('**/api/v1/identity/token/refresh', route => {
    const request = route.request()
    if (request.method() !== 'POST') return route.fallback()
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify(renewal(request)),
    })
  })

  await page.route('**/api/v1/realtime/**', route => route.abort())
  await page.route('**/negotiate**', route => route.abort())
  await page.route('**/api/v1/sse/**', route => route.abort())
}
