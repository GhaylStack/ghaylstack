import { expect, test as base, type Page } from '@playwright/test'

export const testWithListChecks = base.extend({
  page: async ({ page }, run) => {
    let keyWarnings = 0
    page.on('console', message => {
      if (!['warning', 'error'].includes(message.type())) return
      if (/each child in a list should have a unique .?key.? prop|encountered two children with the same key/i.test(message.text())) {
        keyWarnings++
      }
    })
    await run(page)
    expect(keyWarnings, 'React reported missing or duplicate list keys').toBe(0)
  },
})

type ResponseOptions = {
  method?: string
  status?: number
}

type Problem = {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

export async function mockJsonResponse<T>(
  page: Page,
  urlGlob: string,
  body: T,
  { method, status = 200 }: ResponseOptions = {},
): Promise<void> {
  const verb = method?.toUpperCase()
  await page.route(urlGlob, route => {
    if (verb !== undefined && route.request().method().toUpperCase() !== verb) {
      return route.fallback()
    }

    return route.fulfill({
      status,
      contentType: 'application/json',
      body: typeof body === 'string' ? body : JSON.stringify(body),
    })
  })
}

export async function mockProblemDetails(
  page: Page,
  urlGlob: string,
  status: number,
  { title, detail, errors }: Problem,
): Promise<void> {
  const body = JSON.stringify({
    type: `https://httpstatuses.io/${status}`,
    status,
    title: title ?? 'Error',
    detail,
    errors,
  })
  await page.route(urlGlob, route =>
    route.fulfill({ status, contentType: 'application/problem+json', body }),
  )
}
