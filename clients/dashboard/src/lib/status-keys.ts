export const INVOICE_STATUS_KEYS = {
  Draft: "invoices.status.Draft", Issued: "invoices.status.Issued", Paid: "invoices.status.Paid", Void: "invoices.status.Void"
} as const;
export const TOPUP_STATUS_KEYS = {
  Pending: "wallet.status.Pending", Invoiced: "wallet.status.Invoiced", Completed: "wallet.status.Completed",
  Rejected: "wallet.status.Rejected", Cancelled: "wallet.status.Cancelled"
} as const;
export function statusKey<K extends string>(keys: Readonly<Record<string, K>>, status: string): K | undefined {
  return Object.hasOwn(keys, status) ? keys[status] : undefined;
}
