import { expect, test } from '@playwright/test'
import { readFileSync } from 'node:fs'
import { PERMISSION_CATALOG } from '../../src/lib/permissions'
import {
  IMPERSONATION_STATUS_KEYS, INVOICE_STATUS_KEYS, statusKey,
} from '../../src/lib/status-keys'

const contracts = new URL('../../../../src/Modules/', import.meta.url)
const billing = new URL('Billing/Modules.Billing.Contracts/BillingEnums.cs', contracts)
const identity = new URL(
  'Identity/Modules.Identity.Contracts/v1/Impersonation/ImpersonationGrantDto.cs',
  contracts,
)

function enumMembers(file: URL, name: string) {
  // Ignore examples in documentation, attributes and string literals.
  const source = readFileSync(file, 'utf8')
    .replace(/\/\/[^\n]*|\/\*[\s\S]*?\*\/|"(?:\\.|[^"\\])*"/g, ' ')
    .replace(/\[[^\]]*\]/g, ' ')
  const declaration = new RegExp(`\\benum\\s+${name}\\s*(?::\\s*[\\w.]+\\s*)?\\{([^{}]*)\\}`)
  const body = declaration.exec(source)?.[1]
  if (body === undefined) throw new Error(`Missing ${name} declaration in ${file}`)
  const members = body.split(',').map(value => value.trim()).filter(Boolean)
  expect(members, name).not.toHaveLength(0)
  return members.map(member => {
    const identifier = /^([A-Za-z_]\w*)\s*(?:=\s*[+-]?\s*[\d_]+[uUlL]*)?$/.exec(member)?.[1]
    if (!identifier) throw new Error(`Unrecognised ${name} member: ${member}`)
    return identifier
  })
}

function dictionary(locale: string, name: string): Record<string, unknown> {
  const file = new URL(`../../src/locales/${locale}/${name}.json`, import.meta.url)
  return JSON.parse(readFileSync(file, 'utf8'))
}

function checkLabel(labels: Record<string, unknown>, key: string, locale: string) {
  const text = labels[key]
  expect.soft(typeof text === 'string' && text.trim().length > 0, `${locale} / ${key}`).toBe(true)
}

for (const { file, name, catalog, mapping } of [
  { file: billing, name: 'TopupRequestStatus', catalog: 'billing', mapping: null },
  { file: billing, name: 'InvoiceStatus', catalog: 'billing', mapping: INVOICE_STATUS_KEYS },
  {
    file: identity, name: 'ImpersonationGrantStatus', catalog: 'impersonation',
    mapping: IMPERSONATION_STATUS_KEYS,
  },
]) {
  const checkLabels = (locales: readonly string[]) => {
    const members = enumMembers(file, name)
    for (const locale of locales) {
      const labels = dictionary(locale, catalog)
      for (const member of members) {
        const key = mapping === null
          ? 'status.' + member.charAt(0).toLowerCase() + member.slice(1)
          : statusKey(mapping, member)
        if (!key || (mapping !== null && !Object.hasOwn(mapping, member))) {
          throw new Error(`Missing ${name} mapping for ${member}`)
        }
        checkLabel(labels, key, locale)
        const label = labels[key]
        if (locale === 'ar-OM' && typeof label === 'string') {
          // Require an Arabic letter, since digits and diacritics alone are not labels.
          const context = `${locale}/${catalog} — ${key}`
          expect.soft(label, context).toMatch(/(?=\p{Script=Arabic})\p{Letter}/u)
          expect.soft(label, context).not.toMatch(/\p{Script=Latin}/u)
        }
      }
    }
  }

  test(`every ${name} member has a label in both status catalogs`, () => {
    checkLabels(['en-US', 'pt-BR'])
  })

  test(`ar-OM/${catalog} has a label for every ${name} member`, () => {
    checkLabels(['ar-OM'])
  })
}

test('status lookup distinguishes grant states from invalid or inherited names', () => {
  expect(statusKey(IMPERSONATION_STATUS_KEYS, 'Active')).toBe('status.active')
  expect(statusKey(IMPERSONATION_STATUS_KEYS, 'Suspended')).toBeUndefined()
  for (const name of ['constructor', 'toString', '__proto__', 'NotAnInvoiceState']) {
    expect(statusKey(INVOICE_STATUS_KEYS, name)).toBeUndefined()
  }
})

for (const locale of ['en-US', 'pt-BR', 'ar-OM']) {
  test(`${locale} provides role editor headings, descriptions and permission labels`, () => {
    const labels = dictionary(locale, 'roles')
    const groups = new Set(PERMISSION_CATALOG.map(group => group.key))
    const names = new Set(PERMISSION_CATALOG.flatMap(group => group.entries.map(entry => entry.name)))
    expect(groups.size).toBeGreaterThanOrEqual(8)
    expect(names.size).toBeGreaterThanOrEqual(36)
    for (const key of groups) {
      checkLabel(labels, `perm.group.${key}`, locale)
      checkLabel(labels, `perm.blurb.${key}`, locale)
    }
    for (const name of names) {
      expect.soft(name).toMatch(/^Permissions\./)
      checkLabel(labels, `perm.entry.${name}`, locale)
    }
  })
}
