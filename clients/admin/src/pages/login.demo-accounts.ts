declare const __GHAYL_ADMIN_DEMO_JSON__: string | undefined

export interface DemoAccount {
  email: string
  password: string
  tenant: string
  label: string
  initials: string
  persona: string
}

const fields: (keyof DemoAccount)[] = [
  'email', 'password', 'tenant', 'label', 'initials', 'persona',
]

function isOperator(value: unknown): value is DemoAccount {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return false
  const record = value as Partial<Record<keyof DemoAccount, unknown>>
  const keys = Object.keys(record)
  if (keys.length !== fields.length) return false
  for (const field of fields) {
    const item = record[field]
    if (!keys.includes(field) || typeof item !== 'string' || !item.trim()) return false
  }
  return typeof record.email === 'string' && /^[^@\s]+@[^@\s]+$/.test(record.email)
}

function readOperator(json: string): DemoAccount[] {
  try {
    const candidate: unknown = JSON.parse(json)
    return isOperator(candidate) ? [candidate] : []
  } catch {
    // Parse errors can include the source text. Keep the chooser unavailable.
    return []
  }
}

// Only the local admin dev server defines the synthetic operator seed.
export const ADMIN_DEMO_ACCOUNTS: DemoAccount[] =
  import.meta.env?.DEV === true &&
  import.meta.env.PROD === false &&
  import.meta.env.MODE === 'development' &&
  typeof window !== 'undefined' &&
  ['localhost', '127.0.0.1', '[::1]'].includes(window.location.hostname) &&
  typeof __GHAYL_ADMIN_DEMO_JSON__ === 'string'
    ? readOperator(__GHAYL_ADMIN_DEMO_JSON__)
    : []

export const DEMO_PASSWORD = ADMIN_DEMO_ACCOUNTS[0]?.password ?? ''
