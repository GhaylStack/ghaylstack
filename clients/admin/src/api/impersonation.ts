import { post } from "./transport"

export type StartImpersonationInput = {
    targetUserId: string;
    targetTenantId: string;
    reason: string;
    durationMinutes?: number;
};
export type ImpersonationResponse = {
    accessToken: string;
    accessTokenExpiresAt: string;
    actorUserId: string;
    actorTenantId: string;
    impersonatedUserId: string;
    impersonatedTenantId: string;
};

export function startImpersonation(input: StartImpersonationInput) {
  return post<ImpersonationResponse>("/identity/impersonation/start", {
    ...input, reason: input.reason.trim(), durationMinutes: input.durationMinutes ?? 15,
  })
}
