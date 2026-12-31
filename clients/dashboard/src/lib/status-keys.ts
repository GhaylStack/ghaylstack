export const INVOICE_STATUS_KEYS = {
  Draft: "invoices.status.Draft",
  Issued: "invoices.status.Issued",
  Paid: "invoices.status.Paid",
  Void: "invoices.status.Void",
} as const

export const TOPUP_STATUS_KEYS = {
  Pending: "wallet.status.Pending",
  Invoiced: "wallet.status.Invoiced",
  Completed: "wallet.status.Completed",
  Rejected: "wallet.status.Rejected",
  Cancelled: "wallet.status.Cancelled",
} as const

export function statusKey<Value extends string>(
  keys: Readonly<Record<string, Value>>,
  status: string,
): Value | undefined {
  return Object.prototype.hasOwnProperty.call(keys, status) ? keys[status] : undefined
}
