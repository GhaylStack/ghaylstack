import { expect, test } from '@playwright/test'
import { createInstance } from 'i18next'
import { missingKeyFallback } from '../../src/lib/i18n-fallback'

async function isolatedCatalog() {
  const catalog = createInstance()
  await catalog.init({
    lng: 'ar-OM',
    fallbackLng: false,
    defaultNS: 'common',
    ns: ['common', 'billing'],
    parseMissingKeyHandler: missingKeyFallback,
    resources: {
      'ar-OM': { common: { greeting: 'أهلًا بكم في لوحة الفريق' }, billing: {} },
    },
  })
  return catalog
}

test('a missing permission label preserves the exact wording supplied by its caller', async () => {
  const catalog = await isolatedCatalog()
  const label = 'Review pending requests (read only)'
  expect(catalog.t('permissions.Requests.Review', { defaultValue: label })).toBe(label)
})

test('the final status segment supplies a readable label with or without a namespace', async () => {
  const catalog = await isolatedCatalog()
  expect(catalog.t('status.invoiced')).toBe('Invoiced')
  expect(catalog.t('billing:status.refunded')).toBe('Refunded')
  // i18next can consume the namespace before invoking its missing key handler.
  expect(missingKeyFallback('billing:status.refunded')).toBe('Refunded')
})

test('a translated greeting survives the fallback handler unchanged', async () => {
  const catalog = await isolatedCatalog()
  expect(catalog.t('greeting', { defaultValue: 'Welcome back' })).toBe('أهلًا بكم في لوحة الفريق')
})
