declare const __GHAYL_DASHBOARD_DEMO_JSON__: string | undefined

export type DemoTier = 'tenant-admin' | 'manager' | 'support' | 'basic'

export interface DemoAccount {
  email: string
  password: string
  tenant: string
  tenantLabel: string
  firstName: string
  lastName: string
  persona: string
  tier: DemoTier
}

interface DemoGroup {
  tenant: string
  tenantLabel: string
  blurb: string
  accounts: DemoAccount[]
}

// These labels describe personas. The server decides what each user may do.
export const TIER_LABEL: Record<DemoTier, string> = {
  'tenant-admin': 'Tenant administrator',
  manager: 'Manager',
  support: 'Support',
  basic: 'Basic user',
}

const expectedTiers: DemoTier[][] = [
  ['tenant-admin'],
  ['tenant-admin', 'manager', 'support', 'basic', 'basic'],
  ['tenant-admin', 'basic'],
]

function hasFields<K extends string>(value: unknown, ...fields: K[]): value is Record<K, unknown> {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return false
  const keys = Object.keys(value)
  return fields.length === keys.length && fields.every(field => keys.includes(field))
}

function hasText(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function readGroup(value: unknown, tiers: DemoTier[], password: string): DemoGroup | undefined {
  if (!hasFields(value, 'tenant', 'tenantLabel', 'blurb', 'accounts')) return
  const { tenant, tenantLabel, blurb, accounts } = value
  if (!hasText(tenant) || !hasText(tenantLabel) || !hasText(blurb)) return
  if (!Array.isArray(accounts) || accounts.length !== tiers.length) return

  const remaining = [...tiers]
  const emails = new Set<string>()
  const members: DemoAccount[] = []
  for (const row of accounts) {
    if (!hasFields(row, 'email', 'firstName', 'lastName', 'persona', 'tier')) return
    const { email, firstName, lastName, persona } = row
    if (!hasText(email) || !/^[^@\s]+@[^@\s]+$/.test(email)) return
    if (!hasText(firstName) || !hasText(lastName) || !hasText(persona)) return

    const tier = remaining.find(candidate => candidate === row.tier)
    if (!tier || emails.has(email.toLowerCase())) return
    remaining.splice(remaining.indexOf(tier), 1)
    emails.add(email.toLowerCase())
    members.push({ email, firstName, lastName, persona, tier, tenant, tenantLabel, password })
  }
  return { tenant, tenantLabel, blurb, accounts: members }
}

function readGroups(json: string): DemoGroup[] {
  let seed: unknown
  try {
    seed = JSON.parse(json)
  } catch {
    // A parse exception may include the supplied credentials.
    return []
  }
  if (!hasFields(seed, 'password', 'groups') || !hasText(seed.password)) return []
  if (!Array.isArray(seed.groups) || seed.groups.length !== expectedTiers.length) return []

  const tenants = new Set<string>()
  const result: DemoGroup[] = []
  for (const [index, tiers] of expectedTiers.entries()) {
    const group = readGroup(seed.groups[index], tiers, seed.password)
    if (!group) return []
    const key = group.tenant.trim().toLowerCase()
    if (tenants.has(key)) return []
    tenants.add(key)
    result.push(group)
  }
  return result
}

// Only the local dashboard dev server defines the synthetic tenant seed.
export const DEMO_ACCOUNT_GROUPS: DemoGroup[] =
  import.meta.env?.DEV === true &&
  import.meta.env.PROD === false &&
  import.meta.env.MODE === 'development' &&
  typeof window !== 'undefined' &&
  ['localhost', '127.0.0.1', '[::1]'].includes(window.location.hostname) &&
  typeof __GHAYL_DASHBOARD_DEMO_JSON__ === 'string'
    ? readGroups(__GHAYL_DASHBOARD_DEMO_JSON__)
    : []

export const DEMO_PASSWORD = DEMO_ACCOUNT_GROUPS[0]?.accounts[0]?.password ?? ''
export const ROOT_PASSWORD = DEMO_PASSWORD
