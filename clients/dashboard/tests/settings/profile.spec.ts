import { expect, test, type Page, type Request } from '@playwright/test'
import { seedAuthedSession, TEST_USER } from '../helpers/auth-seed'
import { DEFAULT_PROFILE, installShellMocks } from '../helpers/shell-mocks'

const endpoint = '**/api/v1/identity/profile'
const initialTag = '"profile-17"'
const externalTag = '"profile-18"'
const photoTag = '"photo-19"'
const firstNameError = 'First name is required.'
const initial = {
  ...DEFAULT_PROFILE,
  firstName: 'Rana',
  lastName: 'Mansour',
  email: 'rana@example.invalid',
  phoneNumber: '',
}

type Options = {
  failure?: 'read' | 'validation'
  weak?: boolean
  photo?: boolean
}

test.beforeEach(async ({ page }) => {
  const permissions = ['Permissions.Files.Upload']
  await seedAuthedSession(page, { ...TEST_USER, permissions })
  await installShellMocks(page, permissions)
})

async function visitProfile(page: Page, options: Options = {}) {
  const writes: Request[] = []
  const images: Request[] = []
  let tag = options.weak ? 'W/' + initialTag : initialTag
  const headers = () => ({ ETag: tag, 'Access-Control-Expose-Headers': 'ETag' })
  const avatar = 'data:image/svg+xml,' + encodeURIComponent(
    '<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20"><circle cx="10" cy="10" r="8"/></svg>',
  )
  const profile = { ...initial, imageUrl: options.photo ? avatar : null }

  await page.route(endpoint + '/image', route => {
    images.push(route.request())
    expect.soft(route.request().method()).toBe('PUT')
    profile.imageUrl = null
    tag = photoTag
    return route.fulfill({ status: 200, json: profile, headers: headers() })
  })

  await page.route(endpoint, route => {
    const request = route.request()
    if (request.method() === 'GET') {
      if (options.failure === 'read') {
        return route.fulfill({
          status: 500,
          contentType: 'application/problem+json',
          json: { status: 500, title: 'Profile unavailable' },
        })
      }
      return route.fulfill({ json: profile, headers: headers() })
    }

    writes.push(request)
    expect.soft(request.method()).toBe('PUT')
    expect.soft(options.failure, 'A failed read must never permit a write').not.toBe('read')
    if (options.failure === 'validation') {
      return route.fulfill({
        status: 400,
        contentType: 'application/problem+json',
        json: { status: 400, title: 'Invalid profile', errors: { FirstName: [firstNameError] } },
      })
    }

    // The fresh tag is available only through a new GET after the conflict.
    if (tag === externalTag && request.headers()['if-match'] !== tag) {
      return route.fulfill({
        status: 412,
        contentType: 'application/problem+json',
        json: { status: 412, title: 'Precondition failed' },
      })
    }

    Object.assign(profile, request.postDataJSON())
    tag = '"profile-20"'
    return route.fulfill({ status: 200, json: profile, headers: headers() })
  })

  await page.goto('/settings/profile')
  const identity = page.getByRole('region', { name: 'Identity' })
  const first = identity.getByRole('textbox', { name: 'First name' })
  if (options.failure !== 'read') {
    await expect(first).toBeVisible()
    await expect(first).toHaveValue(initial.firstName)
  }

  return {
    first,
    last: identity.getByRole('textbox', { name: 'Last name' }),
    phone: identity.getByRole('textbox', { name: /^Phone/ }),
    email: identity.getByRole('textbox', { name: /^Email/ }),
    save: identity.getByRole('button', { name: 'Save changes' }),
    reset: identity.getByRole('button', { name: 'Reset' }),
    saved: page.getByText('Profile saved', { exact: true }),
    warning: identity.getByRole('alert'),
    images,
    writes,
    tags: () => writes.map(request => request.headers()['if-match']),
    editElsewhere() {
      profile.firstName = 'Dalia'
      tag = externalTag
    },
  }
}

test('The loaded identity has a read-only sign-in address', async ({ page }) => {
  const form = await visitProfile(page)
  await expect(form.last).toHaveValue(initial.lastName)
  await expect(form.email).toHaveValue(initial.email)
  await expect(form.email).toBeDisabled()
})

test('Changing the first name activates Save changes', async ({ page }) => {
  const form = await visitProfile(page)
  await expect(form.save).toBeDisabled()
  await form.first.fill('Yara')
  await expect(form.save).toBeEnabled()
})

test('The update carries the edited names and phone but omits email', async ({ page }) => {
  const form = await visitProfile(page)
  const edits = { firstName: 'Mira', lastName: 'Karam', phoneNumber: '+96891234567' }
  await form.first.fill(edits.firstName)
  await form.last.fill(edits.lastName)
  await form.phone.fill(edits.phoneNumber)
  await form.save.click()
  await expect(form.saved).toBeVisible()
  expect(form.writes).toHaveLength(1)
  const body: unknown = form.writes[0]?.postDataJSON()
  expect(body).toMatchObject({ id: initial.id, ...edits })
  expect(body).not.toHaveProperty('email')
})

test('A successful profile PUT announces the save', async ({ page }) => {
  const form = await visitProfile(page)
  await form.first.fill('Zahra')
  await form.save.click()
  await expect(form.saved).toBeVisible()
  expect(form.writes).toHaveLength(1)
})

test('A rejected save displays the server validation error in the failure toast', async ({ page }) => {
  const form = await visitProfile(page, { failure: 'validation' })
  await form.first.fill('Malak')
  await form.save.click()
  const toast = page.getByRole('listitem').filter({ hasText: 'Save failed' })
  await expect(toast.getByText('Save failed', { exact: true })).toBeVisible()
  await expect(toast.getByText(firstNameError, { exact: true })).toBeVisible()
  await expect(form.saved).toHaveCount(0)
})

test('Save preserves the quotes around the original entity tag', async ({ page }) => {
  const form = await visitProfile(page)
  await form.first.fill('Nadia')
  await form.save.click()
  await expect(form.saved).toBeVisible()
  expect(form.tags()).toEqual([initialTag])
})

test('A concurrent edit leaves the first PUT bound to the version shown in the form', async ({ page }) => {
  const form = await visitProfile(page)
  await form.first.fill('Manal')
  form.editElsewhere()
  await form.save.click()
  await expect(form.warning).toBeVisible()
  await expect(form.warning).toContainText('Profile changed elsewhere')
  expect(form.tags()).toEqual([initialTag])
})

test('A 412 keeps the draft and waits for an explicit save with the refreshed tag', async ({ page }) => {
  const form = await visitProfile(page)
  await form.first.fill('Rima')
  form.editElsewhere()
  await form.save.click()
  await expect(form.warning).toBeVisible()
  await expect(form.warning).toContainText('Profile changed elsewhere')
  await expect(form.warning).toContainText('save again')
  await expect(form.save).toBeEnabled()
  await expect(form.first).toHaveValue('Rima')
  await expect(form.saved).toHaveCount(0)
  expect(form.tags()).toEqual([initialTag])

  await form.save.click()
  await expect(form.saved).toBeVisible()
  expect(form.tags()).toEqual([initialTag, externalTag])
  expect(form.writes[1]?.postDataJSON()).toMatchObject({ firstName: 'Rima' })
})

test('Reset discards edits to both the name and the originally empty phone', async ({ page }) => {
  const form = await visitProfile(page)
  await form.first.fill('Laila')
  await form.phone.fill('+96892345678')
  await expect(form.save).toBeEnabled()
  await form.reset.click()
  await expect(form.first).toHaveValue(initial.firstName)
  await expect(form.phone).toHaveValue('')
  await expect(form.save).toBeDisabled()
  expect(form.writes).toHaveLength(0)
})

test('A weak read tag is sent as a strong quoted If-Match value', async ({ page }) => {
  const form = await visitProfile(page, { weak: true })
  await form.first.fill('Lina')
  await form.save.click()
  await expect(form.saved).toBeVisible()
  expect(form.tags()).toEqual([initialTag])
})

test('Removing a photo advances the version for the next identity edit', async ({ page }) => {
  const form = await visitProfile(page, { photo: true })
  const remove = page.getByRole('region', { name: 'Photo' }).getByRole('button', { name: 'Remove' })
  await remove.click()
  await expect(page.getByText('Profile image updated', { exact: true })).toBeVisible()
  await expect(remove).toHaveCount(0)
  expect(form.images).toHaveLength(1)
  await expect(form.first).toHaveValue(initial.firstName)
  await form.first.fill('Sara')
  await form.save.click()
  await expect(form.saved).toBeVisible()
  expect(form.tags()).toEqual([photoTag])
})

test('A failed profile read warns the user and prohibits writes', async ({ page }) => {
  const form = await visitProfile(page, { failure: 'read' })
  await expect(form.warning).toBeVisible()
  await expect(form.warning).toContainText('saving is disabled until the profile loads')
  await expect(form.save).toBeDisabled()
  expect(form.writes).toHaveLength(0)
  expect(form.images).toHaveLength(0)
})
