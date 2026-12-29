import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"

export type TopupRequestStatus = "Pending" | "Invoiced" | "Completed" | "Rejected" | "Cancelled" | (string & Record<never, never>);
export type TopupRequestDto = {
    id: string;
    tenantId: string;
    amount: number;
    currency: string;
    note?: string | null;
    status: TopupRequestStatus;
    invoiceId?: string | null;
    requestedBy?: string | null;
    decisionNote?: string | null;
    createdAtUtc: string;
    decidedAtUtc?: string | null;
    completedAtUtc?: string | null;
};
export type ListTopupRequestsParams = {
    tenantId?: string;
    status?: TopupRequestStatus;
    pageNumber?: number;
    pageSize?: number;
};

const base = "/billing/wallet/topup-requests"

export function listTopupRequests(params: ListTopupRequestsParams = {}) {
  return apiFetch<PagedResponse<TopupRequestDto>>(search(base, {
    ...params, pageNumber: params.pageNumber ?? 1, pageSize: params.pageSize ?? 20,
  }))
}

export const approveTopupRequest = (id: string, note?: string) =>
  post<string>(base + "/" + segment(id) + "/approve", { note: note?.trim() || null })
export const rejectTopupRequest = (id: string, reason?: string) =>
  post<string>(base + "/" + segment(id) + "/reject", { reason: reason?.trim() || null })
