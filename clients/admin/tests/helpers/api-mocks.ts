import type { Page } from '@playwright/test'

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
