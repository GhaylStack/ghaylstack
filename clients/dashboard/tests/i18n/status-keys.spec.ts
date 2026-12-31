import { readFileSync } from 'node:fs'
import { expect, test } from '@playwright/test'
import { INVOICE_STATUS_KEYS, TOPUP_STATUS_KEYS, statusKey } from '../../src/lib/status-keys'

const billing = 'Billing/Modules.Billing.Contracts/BillingEnums.cs'
const ticketDtos = 'Tickets/Modules.Tickets.Contracts/Dtos/'

function enumMembers(path: string, name: string) {
  const file = new URL('../../../../src/Modules/' + path, import.meta.url)
  const source = readFileSync(file, 'utf8').replace(/\/\*[\s\S]*?\*\/|\/\/[^\r\n]*/g, '')
  const declaration = new RegExp(`\\benum\\s+${name}\\b(?:\\s*:\\s*[\\w.]+)?\\s*\\{([^{}]*)\\}`)
  const body = declaration.exec(source)?.[1]
  if (!body) throw new Error(`Missing or empty enum ${name} in ${path}`)

  // Remove member attributes before splitting so their arguments cannot create extra members.
  const fields = body.replace(/\[[^\]]*]/g, '').split(',').map(field => field.trim()).filter(Boolean)
  expect(fields.length, name).toBeGreaterThan(0)
  return fields.map(field => {
    const member = /^@?([A-Za-z_]\w*)\s*(?:=\s*[+-]?\s*(?:[\d_]+|0[xX][\da-fA-F_]+)[uUlL]*)?$/.exec(field)
    if (!member) throw new Error(`Unrecognized member in ${name}: ${field}`)
    return member[1]
  })
}

test('status lookup only returns an explicitly registered value', () => {
  expect(statusKey(INVOICE_STATUS_KEYS, 'Paid')).toBe('invoices.status.Paid')
  expect(statusKey(INVOICE_STATUS_KEYS, 'constructor')).toBeUndefined()
  expect(statusKey(INVOICE_STATUS_KEYS, 'toString')).toBeUndefined()
  expect(statusKey(TOPUP_STATUS_KEYS, 'Expired')).toBeUndefined()
})

const contracts = [
  {
    name: 'InvoiceStatus',
    file: billing,
    catalog: 'subscription',
    lookup: (member: string) => statusKey(INVOICE_STATUS_KEYS, member),
  },
  {
    name: 'TopupRequestStatus',
    file: billing,
    catalog: 'subscription',
    lookup: (member: string) => statusKey(TOPUP_STATUS_KEYS, member),
  },
  {
    name: 'TicketStatus',
    file: ticketDtos + 'TicketStatus.cs',
    catalog: 'tickets',
    lookup: (member: string) => 'status.' + member,
  },
  {
    name: 'TicketPriority',
    file: ticketDtos + 'TicketPriority.cs',
    catalog: 'tickets',
    lookup: (member: string) => 'priority.' + member,
  },
]

for (const { name, file, catalog, lookup } of contracts) {
  const checkLabels = (locales: readonly string[]) => {
    const keys = enumMembers(file, name).map(member => {
      const key = lookup(member)
      if (!key) throw new Error(`Missing translation mapping for ${name}.${member}`)
      return key
    })
    for (const locale of locales) {
      const path = new URL(`../../src/locales/${locale}/${catalog}.json`, import.meta.url)
      const labels: Record<string, unknown> = JSON.parse(readFileSync(path, 'utf8'))
      for (const key of keys) {
        const label = labels[key]
        const context = `${locale}/${catalog} — ${key}`
        expect.soft(label, context).toEqual(expect.any(String))
        if (locale === 'ar-OM' && typeof label === 'string') {
          // Require an Arabic letter, since digits and diacritics alone are not labels.
          expect.soft(label, context).toMatch(/(?=\p{Script=Arabic})\p{Letter}/u)
          expect.soft(label, context).not.toMatch(/\p{Script=Latin}/u)
        }
      }
    }
  }

  test(`every ${name} member has a label in both copies of ${catalog}`, () => {
    checkLabels(['en-US', 'pt-BR'])
  })

  test(`ar-OM/${catalog} has a label for every ${name} member`, () => {
    checkLabels(['ar-OM'])
  })
}
