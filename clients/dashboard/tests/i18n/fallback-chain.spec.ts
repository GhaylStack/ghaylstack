import { expect, test } from '@playwright/test'
import { createInstance } from 'i18next'
import { fallbackChain, missingKeyFallback } from '../../src/lib/i18n-fallback'

// This instance exercises a hypothetical deployment without changing the app's locale list.
const supported = ['en-US', 'pt-BR'] as const

async function translatedMenu() {
  const menu = createInstance()
  await menu.init({
    lng: 'pt-BR',
    supportedLngs: [...supported],
    fallbackLng: fallbackChain('pt-BR', supported),
    parseMissingKeyHandler: missingKeyFallback,
    defaultNS: 'menu',
    resources: {
      'pt-BR': { menu: { open: 'Abrir a pasta' } },
      'en-US': { menu: { open: 'Open folder', pin: 'Keep in quick access' } },
    },
  })
  return menu
}

test('an untranslated menu action uses the English resource', async () => {
  const menu = await translatedMenu()
  expect(menu.t('pin')).toBe('Keep in quick access')
})

test('the local translation takes precedence when both catalogs contain the action', async () => {
  const menu = await translatedMenu()
  expect(menu.t('open')).toBe('Abrir a pasta')
})

test('only a supported non-English default adds a step before English', () => {
  expect(fallbackChain('pt-BR', supported)).toEqual(['pt-BR', 'en-US'])
  expect(fallbackChain('en-US', supported)).toBe('en-US')
  expect(fallbackChain('fr-FR', supported)).toBe('en-US')
})
