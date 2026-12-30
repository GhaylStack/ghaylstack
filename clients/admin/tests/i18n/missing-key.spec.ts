import { expect, test } from '@playwright/test'
import { createInstance } from 'i18next'
import { missingKeyFallback } from '../../src/lib/i18n-fallback'

async function translatedGreeting() {
  const session = createInstance()
  await session.init({
    lng: 'ar-OM',
    defaultNS: 'common',
    fallbackLng: false,
    keySeparator: false,
    parseMissingKeyHandler: missingKeyFallback,
    resources: { 'ar-OM': { common: { greeting: 'أهلًا بك في لوحة الإدارة' } } },
  })
  return session
}

test('the permission hint keeps the exact wording supplied by the caller', async () => {
  const session = await translatedGreeting()
  const hint = 'Review archived reports (read only)'
  expect(session.t('perm.entry.Permissions.Archive.Review', { defaultValue: hint })).toBe(hint)
})

test('missing statuses display the final segment without the namespace', async () => {
  const session = await translatedGreeting()
  expect(session.t('status.invoiced')).toBe('Invoiced')
  expect(session.t('billing:status.refunded')).toBe('Refunded')
  // i18next can strip the namespace before invoking the callback.
  expect(missingKeyFallback('billing:status.refunded')).toBe('Refunded')
})

test('an Arabic greeting survives the missing-key handler unchanged', async () => {
  const session = await translatedGreeting()
  expect(session.t('greeting', { defaultValue: 'Welcome' })).toBe('أهلًا بك في لوحة الإدارة')
})
