import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"
import type { ParseKeys } from "i18next"
import { apiBlob } from "@/lib/api-client"
import { INVOICE_STATUS_KEYS, statusKey } from "@/lib/status-keys"

export type InvoiceStatus = "Draft" | "Issued" | "Paid" | "Void" | (string & Record<never, never>);
export type SubscriptionStatus = "Active" | "Suspended" | "Cancelled" | (string & Record<never, never>);
export type InvoiceLineItemKind = "BaseFee" | "Overage" | "Adjustment" | (string & Record<never, never>);
export type PlanInterval = "Monthly" | "Yearly" | (string & Record<never, never>);
export type InvoicePurpose = "Usage" | "Subscription" | (string & Record<never, never>);
export type QuotaResource = "ApiCalls" | "StorageBytes" | "Users" | "ActiveFeatureFlags" | (string & Record<never, never>);
export type BillingPlanDto = {
    id: string;
    key: string;
    name: string;
    currency: string;
    monthlyBasePrice: number;
    overageRates: Partial<Record<QuotaResource, number>>;
    isActive: boolean;
    interval: PlanInterval;
    annualPrice?: number | null;
};
export type CreatePlanInput = {
    key: string;
    name: string;
    currency: string;
    monthlyBasePrice: number;
    overageRates?: Partial<Record<QuotaResource, number>> | null;
    interval?: PlanInterval;
    annualPrice?: number | null;
};
export type UpdatePlanInput = {
    planId: string;
    name: string;
    monthlyBasePrice: number;
    overageRates?: Partial<Record<QuotaResource, number>> | null;
    interval?: PlanInterval;
    annualPrice?: number | null;
};
export type SubscriptionDto = {
    id: string;
    tenantId: string;
    planId: string;
    planKey: string;
    startUtc: string;
    endUtc?: string | null;
    status: SubscriptionStatus;
};
export type AssignSubscriptionInput = {
    tenantId: string;
    planKey: string;
};
export type InvoiceLineItemDto = {
    id: string;
    kind: InvoiceLineItemKind;
    resource?: QuotaResource | null;
    description: string;
    quantity: number;
    unitPrice: number;
    amount: number;
};
export type InvoiceDto = {
    id: string;
    tenantId: string;
    invoiceNumber: string;
    periodYear: number;
    periodMonth: number;
    currency: string;
    subtotalAmount: number;
    status: InvoiceStatus;
    createdAtUtc: string;
    issuedAtUtc?: string | null;
    dueAtUtc?: string | null;
    paidAtUtc?: string | null;
    voidedAtUtc?: string | null;
    notes?: string | null;
    lineItems: InvoiceLineItemDto[];
    purpose: InvoicePurpose;
    periodStartUtc?: string | null;
    periodEndUtc?: string | null;
};
export type ListInvoicesParams = {
    tenantId?: string;
    status?: InvoiceStatus;
    periodYear?: number;
    periodMonth?: number;
    pageNumber?: number;
    pageSize?: number;
};

const plans = "/billing/plans"
const subscriptions = "/billing/subscriptions"
const invoices = "/billing/invoices"
const invoice = (id: string) => invoices + "/" + segment(id)

export function invoiceStatusKey(status: InvoiceStatus): ParseKeys<"billing"> | undefined {
  return statusKey(INVOICE_STATUS_KEYS, status)
}

export function planTermPrice(plan: Pick<BillingPlanDto, "interval" | "monthlyBasePrice" | "annualPrice">) {
  return plan.interval === "Yearly" ? plan.annualPrice ?? 12 * plan.monthlyBasePrice : plan.monthlyBasePrice
}

export function getPlans(includeInactive = false) {
  return apiFetch<BillingPlanDto[]>(search(plans, { includeInactive }))
}

export const createPlan = (input: CreatePlanInput) => post<string>(plans, input)

export function updatePlan(input: UpdatePlanInput) {
  return apiFetch<string>(plans + "/" + segment(input.planId), { method: "PUT", body: JSON.stringify(input) })
}

export const getSubscription = (tenantId?: string) =>
  apiFetch<SubscriptionDto | null>(search(subscriptions, { tenantId }))
export const assignSubscription = (input: AssignSubscriptionInput) => post<string>(subscriptions, input)

export function listInvoices(params: ListInvoicesParams = {}) {
  return apiFetch<PagedResponse<InvoiceDto>>(search(invoices, {
    ...params, pageNumber: params.pageNumber ?? 1, pageSize: params.pageSize ?? 20,
  }))
}

export const getInvoice = (invoiceId: string) => apiFetch<InvoiceDto>(invoice(invoiceId))

export async function downloadInvoicePdf(invoiceId: string, invoiceNumber: string) {
  const data = await apiBlob(invoice(invoiceId) + "/pdf", { headers: { Accept: "application/pdf" } })
  const link = document.createElement("a")
  link.href = URL.createObjectURL(data)
  link.download = invoiceNumber.replace(/[/\\:?*"<>|]/g, "_") + ".pdf"
  try {
    document.body.append(link)
    link.click()
  } finally {
    link.remove()
    window.setTimeout(() => URL.revokeObjectURL(link.href), 1000)
  }
}

export function generateInvoices(periodYear: number, periodMonth: number) {
  return post<{ generated: number }>(invoices + "/generate", { periodYear, periodMonth })
}

export const issueInvoice = (invoiceId: string, dueAtUtc: string | null) =>
  post<string>(invoice(invoiceId) + "/issue", { dueAtUtc })
export const markInvoicePaid = (invoiceId: string) => post<string>(invoice(invoiceId) + "/pay")
export const voidInvoice = (invoiceId: string, reason: string | null) =>
  post<string>(invoice(invoiceId) + "/void", { reason: reason?.trim() || null })
