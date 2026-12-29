import type { ParseKeys } from "i18next";
export type QuotaResource = "ApiCalls" | "StorageBytes" | "Users" | "WebhookDeliveries" | (string & {});
export type UsageSnapshotDto = {
    id: string;
    tenantId: string;
    periodYear: number;
    periodMonth: number;
    resource: QuotaResource;
    usedUnits: number;
    limitUnits: number;
    overage: number;
    capturedAtUtc: string;
};
export type InvoiceStatus = "Draft" | "Issued" | "Paid" | "Void" | (string & {});
export type InvoicePurpose = "Subscription" | "Usage" | (string & {});
export type InvoiceLineItemKind = "BaseFee" | "Overage" | "Adjustment" | (string & {});
export type InvoiceLineItemDto = {
    id: string;
    kind: InvoiceLineItemKind;
    resource?: string | null;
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
    purpose?: InvoicePurpose;
    periodStartUtc?: string | null;
    periodEndUtc?: string | null;
};
export type SubscriptionStatus = "Active" | "Suspended" | "Cancelled" | (string & {});
export type SubscriptionDto = {
    id: string;
    tenantId: string;
    planId: string;
    planKey: string;
    startUtc: string;
    endUtc?: string | null;
    status: SubscriptionStatus;
};
export type TenantExpiryState = "Active" | "InGrace" | "Expired" | (string & {});
export type TenantStatusDto = {
    id: string;
    name: string;
    isActive: boolean;
    validUpto: string;
    hasConnectionString: boolean;
    adminEmail: string;
    issuer?: string | null;
    plan?: string | null;
    expiryState: TenantExpiryState;
    graceEndsUtc: string;
};
export type PagedResult<T> = {
    items: T[];
    totalCount: number;
    pageNumber: number;
    pageSize: number;
    totalPages: number;
    hasNext: boolean;
    hasPrevious: boolean;
};
export type InvoiceSearchParams = {
    status?: InvoiceStatus;
    periodYear?: number;
    periodMonth?: number;
    pageNumber?: number;
    pageSize?: number;
};

import {get, id as encode, params as query} from "./http";
import {ApiRequestError} from "@/lib/api-client";
import {INVOICE_STATUS_KEYS,statusKey} from "@/lib/status-keys";
import {saveBlob} from "@/lib/download";
export function invoiceStatusKey(status: InvoiceStatus): ParseKeys<"subscription"> | undefined {
  return statusKey(INVOICE_STATUS_KEYS,status);
}

export function getUsageSnapshots(params?: {
    periodYear?: number;
    periodMonth?: number;
}): Promise<UsageSnapshotDto[]> {
  return get("/billing/usage"+query(params));
}

export function getMyInvoices(params?: InvoiceSearchParams): Promise<PagedResult<InvoiceDto>> {
  return get("/billing/invoices/me"+query(params));
}

export function getMyInvoice(id: string): Promise<InvoiceDto> {
  return get("/billing/invoices/"+encode(id));
}

export function getMySubscription(): Promise<SubscriptionDto | null> {
  return get<SubscriptionDto|null>("/billing/subscriptions/me")
    .then(value => value ?? null)
    .catch(error => { if (error instanceof ApiRequestError && error.status === 404) return null; throw error; });
}

export function getMyStatus(): Promise<TenantStatusDto> {
  return get("/tenants/me/status");
}

export function downloadInvoicePdf(id: string, invoiceNumber: string): Promise<void> {
  return get<Blob>("/billing/invoices/"+encode(id)+"/pdf",{responseType:"blob"})
    .then(blob => saveBlob(blob,invoiceNumber+".pdf"));
}
