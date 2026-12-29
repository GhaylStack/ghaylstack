import { read, write } from "@/lib/storage";
import { decodeJwt } from "./jwt";

const access = "GhaylStack.dashboard.accessToken";
const refresh = "GhaylStack.dashboard.refreshToken";
const tenant = "GhaylStack.dashboard.tenant";
const grants = "GhaylStack.dashboard.permissions";
const actor = "GhaylStack.dashboard.impersonation.";
const listeners = new Set<() => void>();
const publish = () => listeners.forEach(listener => listener());

export function sessionScope(token = read(access), tenantId = read(tenant)): string {
  const claims = decodeJwt(token);
  return claims?.sub?.trim()
    ? JSON.stringify([tenantId, claims.tenant, claims.sub, claims.act_tenant, claims.act_sub])
    : "";
}
function forgetActor() {
  for (const field of ["actorAccessToken","actorRefreshToken","actorTenant"]) write(actor + field, null);
}
function replace(newAccess: string, newRefresh: string | null, newTenant: string | null) {
  if (sessionScope() !== sessionScope(newAccess, newTenant)) write(grants, null);
  if (!write(refresh, newRefresh || null) || !write(tenant, newTenant) || !write(access, newAccess)) {
    tokenStore.clear();
    throw new Error("Session storage unavailable");
  }
  publish();
}
export const tokenStore = {
  getAccessToken: () => read(access),
  getRefreshToken: () => read(refresh),
  getTenant: () => read(tenant),
  getPermissions(): string[] {
    try {
      const parsed: unknown = JSON.parse(read(grants) || "[]");
      return Array.isArray(parsed) && parsed.every(item => typeof item === "string") ? parsed : [];
    } catch { return []; }
  },
  setPermissions(permissions: string[]) {
    write(grants, JSON.stringify(permissions));
    publish();
  },
  setTokens(accessToken: string, refreshToken: string) { replace(accessToken, refreshToken, read(tenant)); },
  setTenant(tenantId: string) {
    if (tenantId !== read(tenant)) write(grants, null);
    write(tenant, tenantId);
    publish();
  },
  clear() {
    for (const key of [access, refresh, grants]) write(key, null);
    forgetActor();
    publish();
  },
  beginImpersonation(impersonationAccessToken: string, impersonatedTenant: string | null) {
    const previous = read(access);
    if (previous && !decodeJwt(previous)?.act_sub) {
      write(actor+"actorAccessToken", previous);
      write(actor+"actorRefreshToken", read(refresh));
      write(actor+"actorTenant", read(tenant));
    }
    write(grants, null);
    replace(impersonationAccessToken, null, impersonatedTenant ?? decodeJwt(impersonationAccessToken)?.tenant ?? null);
  },
  endImpersonationWithFreshTokens(accessToken: string, refreshToken: string) {
    const previousTenant = read(actor+"actorTenant") ?? decodeJwt(accessToken)?.tenant ?? null;
    forgetActor();
    write(grants, null);
    replace(accessToken, refreshToken, previousTenant);
  },
  restoreStashedActor() {
    const previous = read(actor+"actorAccessToken");
    if (!previous) return false;
    this.endImpersonationWithFreshTokens(previous, read(actor+"actorRefreshToken") ?? "");
    return true;
  },
  hasImpersonationStash: () => Boolean(read(actor+"actorAccessToken")),
  subscribe(listener: () => void) {
    listeners.add(listener);
    return () => { listeners.delete(listener); };
  },
};
export function establishSession(accessToken: string, refreshToken: string, tenantId: string) {
  forgetActor();
  write(grants, null);
  replace(accessToken, refreshToken, tenantId);
}
if (typeof window !== "undefined") {
  window.addEventListener("storage", event => {
    if (!event.key || event.key.startsWith("GhaylStack.dashboard.")) publish();
  });
  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "visible") publish();
  });
}
let controller = new AbortController();
let current = sessionScope();
export const sessionSignal = () => controller.signal;
tokenStore.subscribe(() => {
  const next = sessionScope();
  if (current !== next) {
    current = next;
    const stale = controller;
    controller = new AbortController();
    stale.abort();
  }
});
