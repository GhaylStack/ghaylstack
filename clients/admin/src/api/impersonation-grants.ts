import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"

export type ImpersonationGrantStatus = "Active" | "Ended" | "Revoked" | "Expired";
export type ImpersonationGrantDto = {
    id: string;
    jti: string;
    actorUserId: string;
    actorUserName?: string | null;
    actorTenantId: string;
    impersonatedUserId: string;
    impersonatedUserName?: string | null;
    impersonatedTenantId: string;
    reason: string;
    startedAtUtc: string;
    expiresAtUtc: string;
    endedAtUtc?: string | null;
    revokedAtUtc?: string | null;
    revokedByUserId?: string | null;
    revokedByUserName?: string | null;
    revokeReason?: string | null;
    status: ImpersonationGrantStatus;
};
export type ListGrantsParams = {
    status?: ImpersonationGrantStatus;
    impersonatedTenantId?: string;
    actorUserId?: string;
    take?: number;
};

const base = "/identity/impersonation/grants"
export function listImpersonationGrants(params: ListGrantsParams = {}) {
  return apiFetch<ImpersonationGrantDto[]>(search(base, {
    Status: params.status, ImpersonatedTenantId: params.impersonatedTenantId, ActorUserId: params.actorUserId,
    Take: params.take ?? 100,
  }))
}

export function revokeImpersonationGrant(id: string, reason?: string) {
  return post<ImpersonationGrantDto>(base + "/" + segment(id) + "/revoke", { reason: reason?.trim() || null })
}
