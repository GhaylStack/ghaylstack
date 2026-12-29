import { apiFetch } from "@/lib/api-client"
import { post, segment } from "./transport"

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

const own = "/identity/sessions"
const managed = (id: string) => "/identity/users/" + segment(id) + "/sessions"
const revoke = (base: string, id: string) => apiFetch<void>(base + "/" + segment(id), { method: "DELETE" })
const revokeAll = (base: string) => post<{ revokedCount: number }>(base + "/revoke-all")

export const getMySessions = () => apiFetch<UserSessionDto[]>(own + "/me")
export const revokeMySession = (sessionId: string) => revoke(own, sessionId)
export const revokeAllMySessions = () => revokeAll(own)
export const getUserSessions = (userId: string) => apiFetch<UserSessionDto[]>(managed(userId))
export const adminRevokeUserSession = (userId: string, sessionId: string) => revoke(managed(userId), sessionId)
export const adminRevokeAllUserSessions = (userId: string) => revokeAll(managed(userId))
