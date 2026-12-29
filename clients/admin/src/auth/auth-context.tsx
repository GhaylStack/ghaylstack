import { createContext, useCallback, useEffect, useSyncExternalStore, type ReactNode } from "react"
import { getMyPermissions } from "@/api/users"
import { refreshAccessToken } from "@/lib/api-client"
import { issueToken } from "./api"
import { activityStore } from "./inactivity"
import { decodeJwt, isTokenExpired } from "./jwt"
import { beginSession, cachedPermissions, currentSession, sessionVersion, tokenStore } from "./token-store"

export type AuthUser = {
    id: string;
    email?: string;
    name?: string;
    tenant?: string;
    permissions: string[];
};
export type AuthContextValue = {
    user: AuthUser | null;
    isAuthenticated: boolean;
    isInitializing: boolean;
    permissionsHydrated: boolean;
    login: (input: {
        email: string;
        password: string;
        tenant: string;
        twoFactorCode?: string;
    }) => Promise<void>;
    logout: () => void;
    refreshPermissions: () => Promise<void>;
};

export const AuthContext = createContext<AuthContextValue | null>(null)

let permissionRequest: { scope: AbortSignal, work: Promise<void> } | undefined

function hydrate() {
  const scope = currentSession()
  if (permissionRequest?.scope === scope) return permissionRequest.work
  const work = getMyPermissions().catch(() => []).then(grants => {
    if (!scope.aborted) tokenStore.setPermissions(grants)
  }).finally(() => {
    if (permissionRequest?.scope === scope) permissionRequest = undefined
  })
  permissionRequest = { scope, work }
  return work
}

function asUser(access: string | null, tenant: string | null, grants: string[] | null): AuthUser | null {
  const claims = decodeJwt(access)
  if (!claims || typeof claims.sub !== "string" || !claims.sub.trim()) return null
  if (claims.tenant && tenant && claims.tenant !== tenant) return null
  return {
    id: claims.sub, tenant: tenant || claims.tenant,
    email: typeof claims.email === "string" ? claims.email : undefined,
    name: typeof claims.name === "string" ? claims.name : undefined,
    permissions: grants ?? [],
  }
}

async function restore(scope: AbortSignal) {
  try {
    await refreshAccessToken()
    scope.throwIfAborted()
    if (isTokenExpired(decodeJwt(tokenStore.getAccessToken()))) tokenStore.clear()
  } catch {
    if (!scope.aborted) tokenStore.clear()
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  useSyncExternalStore(tokenStore.subscribe, sessionVersion)
  const access = tokenStore.getAccessToken()
  const refresh = tokenStore.getRefreshToken()
  const tenant = tokenStore.getTenant()
  const grants = cachedPermissions()
  const user = asUser(access, tenant, grants)
  const expired = isTokenExpired(decodeJwt(access))
  const restoring = !!(user && expired && refresh)
  const signedIn = !!user && !expired
  const ready = grants !== null

  useEffect(() => {
    const scope = currentSession()
    if (restoring) {
      void restore(scope)
    } else if (!signedIn) {
      if (access || refresh || ready) tokenStore.clear()
    } else if (!ready) {
      void hydrate()
    }
  }, [access, refresh, signedIn, restoring, ready, tenant])

  const login = useCallback<AuthContextValue["login"]>(async input => {
    const scope = currentSession()
    const issued = await issueToken(input)
    scope.throwIfAborted()
    if (!asUser(issued.accessToken, input.tenant, null) || !issued.refreshToken ||
        isTokenExpired(decodeJwt(issued.accessToken))) throw new Error("Invalid session")
    activityStore.set(Date.now())
    beginSession(input.tenant, issued.accessToken, issued.refreshToken)
    if (!tokenStore.getAccessToken()) throw new Error("Storage unavailable")
    await hydrate()
  }, [])

  const value: AuthContextValue = {
    user: signedIn ? user : null, isAuthenticated: signedIn, isInitializing: restoring,
    permissionsHydrated: signedIn && ready, login, logout: tokenStore.clear, refreshPermissions: hydrate,
  }
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
