export const INVOICE_STATUS_KEYS = {
  Draft: "status.draft", Issued: "status.issued", Paid: "status.paid", Void: "status.void",
} as const

export const IMPERSONATION_STATUS_KEYS = {
  Active: "status.active", Ended: "status.ended", Revoked: "status.revoked", Expired: "status.expired",
} as const

export function statusKey<K extends string>(keys: Readonly<Record<string, K>>, status: string): K | undefined {
  return Object.hasOwn(keys, status) ? keys[status] : undefined
}
