import type { ParseKeys } from "i18next";
import type { PagedResult } from "@/api/billing";
export type WalletTransactionKind = "Credit" | "Debit" | "Adjustment" | (string & {});
export type WalletStatus = "Active" | "Suspended" | "Closed" | (string & {});
export type WalletTransactionDto = {
    id: string;
    amount: number;
    kind: WalletTransactionKind;
    description: string;
    referenceId?: string | null;
    createdAtUtc: string;
};
export type WalletDto = {
    id: string;
    tenantId: string;
    currency: string;
    balance: number;
    status: WalletStatus;
    createdAtUtc: string;
    recentTransactions: WalletTransactionDto[];
    supportsCurrencyAwareTopups?: boolean;
};
export type TopupRequestStatus = "Pending" | "Invoiced" | "Completed" | "Rejected" | "Cancelled" | (string & {});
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
export type CreateTopupRequestInput = {
    amount: number;
    currency: string;
    note?: string;
};
export type TopupRequestSearchParams = {
    status?: TopupRequestStatus;
    pageNumber?: number;
    pageSize?: number;
};

import {get, send, params as query} from "./http";
import {TOPUP_STATUS_KEYS,statusKey} from "@/lib/status-keys";
export function topupStatusKey(status: TopupRequestStatus): ParseKeys<"subscription"> | undefined {
  return statusKey(TOPUP_STATUS_KEYS,status);
}

export function getMyWallet(): Promise<WalletDto> {
  return get("/billing/wallet/me");
}

export function createTopupRequest(input: CreateTopupRequestInput): Promise<string> {
  const note = input.note?.trim() || undefined;
  return send("POST","/billing/wallet/topup-requests",{...input,note});
}

export function getMyTopupRequests(params?: TopupRequestSearchParams): Promise<PagedResult<TopupRequestDto>> {
  return get("/billing/wallet/topup-requests/me"+query({pageNumber:1,pageSize:20,...params}));
}
