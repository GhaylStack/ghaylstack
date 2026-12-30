import { expect, test } from '@playwright/test'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = fileURLToPath(new URL('../../src/locales/', import.meta.url))
const namespaces = [
  'audits', 'auth', 'billing', 'common', 'dashboard', 'health', 'impersonation', 'nav',
  'notifications', 'roles', 'sessions', 'settings', 'tenants', 'users', 'webhooks',
]
const categories = ['zero', 'one', 'two', 'few', 'many', 'other']
type Messages = Map<string, string>

function stems(locale: string) {
  try {
    return readdirSync(join(root, locale))
      .filter(file => file.endsWith('.json'))
      .map(file => file.slice(0, -5))
      .sort()
  } catch (error) {
    if (locale !== 'en-US' && (error as NodeJS.ErrnoException).code === 'ENOENT') return []
    throw error
  }
}

function readMessages(locale: string, namespace: string): Messages {
  const file = join(root, locale, namespace + '.json')
  const messages: Messages = new Map()
  if (locale !== 'en-US' && !stems(locale).includes(namespace)) return messages
  const data: unknown = JSON.parse(readFileSync(file, 'utf8'))
  if (typeof data !== 'object' || data === null || Array.isArray(data)) {
    throw new Error(`${file} must contain a flat dictionary`)
  }
  for (const [key, value] of Object.entries(data)) {
    if (typeof value !== 'string') throw new Error(`${file} has a non-string value at ${key}`)
    messages.set(key, value)
  }
  return messages
}

function pluralBase(key: string) {
  const split = key.lastIndexOf('_')
  return split > 0 && categories.includes(key.slice(split + 1)) ? key.slice(0, split) : undefined
}

function variables(message: string) {
  return Array.from(message.matchAll(/\{\{([^{}]+)\}\}/g), ([, field = '']) =>
    field.replace(/,.*/s, '').trim().replace(/^-\s*/, ''),
  ).sort()
}

function reference(english: Messages, key: string) {
  const exact = english.get(key)
  const base = pluralBase(key)
  if (exact !== undefined || !base) return exact
  return english.get(base + '_other') ?? english.get(base + '_one') ?? english.get(base + '_many')
}

test('the English file list fixes the namespace inventory', () => {
  expect(stems('en-US')).toEqual(namespaces)
})

for (const locale of ['pt-BR', 'ar-OM']) {
  test(`${locale} ships only namespaces defined in English`, () => {
    const known = new Set(stems('en-US'))
    expect(stems(locale).filter(name => !known.has(name))).toEqual([])
  })

  for (const namespace of namespaces) {
    test(`${locale}/${namespace} uses known keys or additional plural forms`, () => {
      const english = readMessages('en-US', namespace)
      const translated = readMessages(locale, namespace)
      const unsupported = [...translated.keys()].filter(key => {
        if (english.has(key)) return false
        const base = pluralBase(key)
        return !base || !categories.some(form => english.has(`${base}_${form}`))
      })
      expect(unsupported).toEqual([])
    })

    test(`${locale}/${namespace} preserves the names and counts of interpolated fields`, () => {
      const english = readMessages('en-US', namespace)
      const mismatches = []
      for (const [key, message] of readMessages(locale, namespace)) {
        const source = reference(english, key)
        if (source === undefined) continue
        const expected = variables(source)
        const actual = variables(message)
        if (expected.length !== actual.length || expected.some((name, i) => name !== actual[i])) {
          mismatches.push({ key, expected, actual })
        }
      }
      expect(mismatches).toEqual([])
    })
  }
}
