import { expect, test, type Page } from '@playwright/test'
import { mockJsonResponse } from '../helpers/api-mocks'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { installShellMocks } from '../helpers/shell-mocks'

const approval = 'Permissions.Workflows.Approve'
const rights = [
  'Permissions.Workflows.Request',
  approval,
  'Permissions.Workflows.Delegate',
  'Permissions.Workflows.ManageDefinitions',
]
const api = '**/api/v1/workflows'
const unit = { id: 'north-depot', name: 'North depot' }
const path = {
  id: 'dispatch-v2',
  familyId: 'dispatch',
  unitId: unit.id,
  version: 2,
  name: 'Dispatch check',
  preventSelfApproval: true,
  active: true,
  steps: [{ name: 'Supervisor', assigneeKind: 'User', targetId: 'shift-lead' }],
}
const pending = {
  id: 'packing-slip-84',
  versionId: path.id,
  unitId: unit.id,
  requesterId: 'packer',
  subject: 'Release parcel 84',
  sourceType: null,
  sourceId: null,
  status: 'Pending',
  step: 1,
  revision: 3,
}

async function prepare(page: Page, language = 'en-US', permissions = rights) {
  await seedAuthedSession(page, TEST_USER)
  await page.addInitScript(locale => localStorage.setItem('GhaylStack.dashboard.lng', locale), language)
  await installShellMocks(page, permissions)
  await mockJsonResponse(page, `${api}/definitions`, [path], { method: 'GET' })
  await mockJsonResponse(
    page,
    `${api}/units?permission=Permissions.Workflows.ManageDefinitions`,
    [unit],
    { method: 'GET' },
  )
  await mockJsonResponse(page, `${api}/requests`, [{ ...pending, requesterId: TEST_USER.sub }], { method: 'GET' })
  await mockJsonResponse(page, `${api}/tasks`, [pending], { method: 'GET' })
}

test('a new approval path version starts with the current step and accepts another', async ({ page }) => {
  await prepare(page)
  await page.goto('/workflows/definitions')
  const current = page.getByRole('region', { name: path.name })
  await current.getByRole('button', { name: 'New version' }).click()
  const editor = page.getByRole('dialog', { name: 'New version' })
  const names = editor.getByRole('textbox', { name: 'Step name', exact: true })
  await expect(names).toHaveValue('Supervisor')
  await editor.getByRole('button', { name: 'Add step' }).click()
  await expect(names).toHaveCount(2)
  await expect(names.first()).toHaveValue('Supervisor')
})

test('the designated substitute can approve the assigned revision without direct permissions', async ({ page }) => {
  await prepare(page, 'en-US', [])
  await mockJsonResponse(page, '**/api/v1/identity/permissions', [])
  const assignment = {
    request: pending,
    definition: path,
    history: [],
    attachments: [],
    canDecide: true,
    canEdit: false,
  }
  await mockJsonResponse(page, `${api}/requests/${pending.id}`, assignment, { method: 'GET' })
  const endpoint = `${api}/requests/act`
  await mockJsonResponse(page, endpoint, JSON.stringify(pending.id), { method: 'POST' })

  await page.goto('/workflows/tasks')
  await page.getByRole('link', { name: pending.subject }).click()
  const detail = page.getByRole('region', { name: pending.subject })
  await expect(detail).toBeVisible()
  await expect(detail.getByRole('button', { name: /Edit/ })).toHaveCount(0)
  const comment = 'Verified the parcel count against the manifest.'
  await detail.getByRole('textbox', { name: 'Comment' }).fill(comment)
  const sent = page.waitForRequest(endpoint)
  await detail.getByRole('button', { name: 'Approve', exact: true }).click()
  const request = await sent
  expect(request.method()).toBe('POST')
  expect(request.postDataJSON()).toStrictEqual({
    id: pending.id,
    action: 'Approve',
    expectedRevision: 3,
    comment,
  })
})

test('the Arabic request list links the pending subject to its details', async ({ page }) => {
  await prepare(page, 'ar-OM')
  await page.goto('/workflows/requests')
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl')
  await expect(page.getByRole('heading', { name: 'طلباتي', exact: true })).toBeVisible()
  const link = page.getByRole('link', { name: pending.subject, exact: true })
  await expect(link).toBeVisible()
  await expect(link).toHaveAttribute('href', `/workflows/requests/${pending.id}`)
})

test('a grantor sees the revoked delegation without a second revoke control', async ({ page }) => {
  await prepare(page)
  const now = Date.now()
  const day = 86_400_000
  const grant = {
    id: 'morning-shift',
    unitId: unit.id,
    grantorId: TEST_USER.sub,
    delegateId: 'relief-lead',
    permission: approval,
    startsAt: new Date(now - 3 * day).toISOString(),
    endsAt: new Date(now + 7 * day).toISOString(),
    revokedAt: new Date(now - day).toISOString(),
  }
  await mockJsonResponse(page, `${api}/delegations`, [grant], { method: 'GET' })

  await page.goto('/workflows/delegations')
  await expect(page.getByRole('heading', { name: /Revoked/ })).toBeVisible()
  await expect(page.getByText(grant.grantorId, { exact: true })).toBeVisible()
  await expect(page.getByText(grant.delegateId, { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: /Revoke/ })).toHaveCount(0)
})
