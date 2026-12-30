import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { isDeepStrictEqual } from 'node:util'
import { expect, test } from '@playwright/test'

const locales = fileURLToPath(new URL('../../src/locales/', import.meta.url))
const namespaces = [
  'activity',
  'audits',
  'auth',
  'catalog',
  'chat',
  'commandPalette',
  'common',
  'files',
  'health',
  'identity',
  'notifications',
  'organizations',
  'overview',
  'reports',
  'settings',
  'subscription',
  'system',
  'tickets',
  'workflows',
]

function stems(locale: string) {
  return readdirSync(join(locales, locale), { withFileTypes: true })
    .filter(file => file.isFile() && file.name.endsWith('.json'))
    .map(file => file.name.slice(0, -5))
    .sort()
}

function dictionary(locale: string, name: string) {
  const file = join(locales, locale, name + '.json')
  let raw: string
  try {
    raw = readFileSync(file, 'utf8')
  } catch (error) {
    // Only an absent translation can defer the entire namespace to English.
    if (locale !== 'en-US' && (error as NodeJS.ErrnoException).code === 'ENOENT') {
      return new Map<string, string>()
    }
    throw error
  }

  const data: unknown = JSON.parse(raw)
  if (!data || typeof data !== 'object' || Array.isArray(data)) {
    throw new Error(`Expected a flat dictionary in ${file}`)
  }
  const result = new Map<string, string>()
  for (const [key, text] of Object.entries(data)) {
    if (typeof text !== 'string') throw new Error(`Expected text for ${key} in ${file}`)
    result.set(key, text)
  }
  return result
}

function pluralStem(key: string) {
  return /^(.+)_(zero|one|two|few|many|other)$/.exec(key)?.[1]
}

function referenceFor(key: string, english: Map<string, string>) {
  if (english.has(key)) return english.get(key)
  const stem = pluralStem(key)
  if (!stem) return undefined
  return english.get(stem + '_other') ?? english.get(stem + '_one') ?? english.get(stem + '_many')
}

function variables(value: string) {
  // Keep repeated substitutions. Formatters and the unescaped marker do not rename the input.
  return Array.from(value.matchAll(/{{\s*-?\s*([^,{}]+)(?:,[^{}]*)?}}/g), part => part[1].trim()).sort()
}

test('English contains the complete set of dashboard namespaces', () => {
  expect(stems('en-US')).toEqual(namespaces)
})

for (const locale of ['ar-OM', 'pt-BR']) {
  test(`${locale} contains no standalone namespaces`, () => {
    const reference = new Set(stems('en-US'))
    expect(stems(locale).filter(name => !reference.has(name))).toEqual([])
  })

  for (const name of namespaces) {
    test(`${locale}/${name} uses English keys or plural variants of English counts`, () => {
      const english = dictionary('en-US', name)
      const translation = dictionary(locale, name)
      const plurals = new Set(Array.from(english.keys(), pluralStem).filter(Boolean))
      const unknown = Array.from(translation.keys()).filter(key =>
        !english.has(key) && !plurals.has(pluralStem(key)),
      )
      expect(unknown).toEqual([])
    })

    test(`${locale}/${name} preserves every interpolation variable and its frequency`, () => {
      const english = dictionary('en-US', name)
      const mismatches = []
      for (const [key, translation] of dictionary(locale, name)) {
        const reference = referenceFor(key, english)
        if (reference === undefined) continue
        const expected = variables(reference)
        const actual = variables(translation)
        if (!isDeepStrictEqual(expected, actual)) mismatches.push({ key, expected, actual })
      }
      expect(mismatches).toEqual([])
    })
  }
}
