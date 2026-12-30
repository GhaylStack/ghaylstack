import { expect, test } from '@playwright/test'
import { createInstance } from 'i18next'
import { fallbackChain, missingKeyFallback } from '../../src/lib/i18n-fallback'

// The synthetic deployment supports a locale outside the operator UI.
const supported = ['en-US', 'pt-BR'] as const

async function portugueseSession() {
  const session = createInstance()
  await session.init({
    lng: 'pt-BR',
    supportedLngs: [...supported],
    fallbackLng: fallbackChain('pt-BR', supported),
    parseMissingKeyHandler: missingKeyFallback,
    resources: {
      'en-US': { translation: { saved: 'Report saved', empty: 'No reports yet' } },
      'pt-BR': { translation: { saved: 'Relatório salvo' } },
    },
  })
  return session
}

test('a missing deployment string resolves from the English catalog', async () => {
  const session = await portugueseSession()
  expect(session.t('empty')).toBe('No reports yet')
})

test('a supplied local string takes precedence over English', async () => {
  const session = await portugueseSession()
  expect(session.t('saved')).toBe('Relatório salvo')
})

test('only a supported non-English default adds a step before English', () => {
  expect(fallbackChain('pt-BR', supported)).toEqual(['pt-BR', 'en-US'])
  expect(fallbackChain('en-US', supported)).toBe('en-US')
  expect(fallbackChain('fr-FR', supported)).toBe('en-US')
})
