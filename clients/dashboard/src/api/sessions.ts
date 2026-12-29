import type { PagedResponse } from "@/api/catalog";
export type UserSessionDto = {
    id: string;
    userId?: string | null;
    userName?: string | null;
    userEmail?: string | null;
    ipAddress?: string | null;
    deviceType?: string | null;
    browser?: string | null;
    browserVersion?: string | null;
    operatingSystem?: string | null;
    osVersion?: string | null;
    createdAt: string;
    lastActivityAt: string;
    expiresAt: string;
    isActive: boolean;
    isCurrentSession: boolean;
};
export type TenantSessionsParams = {
    includeInactive?: boolean;
    search?: string;
    pageNumber?: number;
    pageSize?: number;
};

import { get, send, id as encode, params as query } from "./http";
import {adminRevokeUserSession, adminRevokeAllUserSessions as revokeAll} from "./identity";
export function getMySessions(): Promise<UserSessionDto[]> {
  return get("/identity/sessions/me");
}

export function revokeSession(sessionId: string): Promise<void> {
  return send("DELETE","/identity/sessions/"+encode(sessionId));
}

export function revokeAllOtherSessions(exceptSessionId: string): Promise<{
    revokedCount: number;
}> {
  return send("POST","/identity/sessions/revoke-all",{exceptSessionId});
}

export function getTenantSessions(params?: TenantSessionsParams): Promise<PagedResponse<UserSessionDto>> {
  return get("/identity/sessions"+query({pageNumber:1,pageSize:50,...params,includeInactive:params?.includeInactive || undefined}));
}

export function adminRevokeUserSessionById(userId: string, sessionId: string): Promise<void> {
  return adminRevokeUserSession(userId,sessionId);
}

export function adminRevokeAllUserSessions(userId: string): Promise<{
    revokedCount: number;
}> {
  return revokeAll(userId);
}
