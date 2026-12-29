import { type ReactNode } from "react";
export type AuthUser = {
    id: string;
    email?: string;
    name?: string;
    tenant?: string;
    permissions: string[];
};
export type ImpersonationInfo = {
    actorUserId: string;
    actorTenant?: string;
    actorName?: string;
};
export type AuthContextValue = {
    user: AuthUser | null;
    isAuthenticated: boolean;
    isInitializing: boolean;
    permissionsHydrated: boolean;
    impersonation: ImpersonationInfo | null;
    login: (input: {
        email: string;
        password: string;
        tenant: string;
        twoFactorCode?: string;
    }) => Promise<void>;
    logout: () => void;
    refreshPermissions: () => Promise<void>;
    beginImpersonation: (input: {
        targetUserId: string;
        targetTenantId: string;
        reason?: string;
    }) => Promise<void>;
    stopImpersonation: () => Promise<{
        signedOut: boolean;
    }>;
};

import { createContext,useCallback,useEffect,useState,useSyncExternalStore } from "react";
import {toast} from "sonner";
import { getMyPermissions,startImpersonation,endImpersonation } from "@/api/identity";
import { aborted, ApiRequestError,isAbort,refreshAccessToken } from "@/lib/api-client";
import i18n from "@/i18n";
import {establishSession,sessionScope,sessionSignal,tokenStore} from "./token-store";
import { decodeJwt,isTokenExpired } from "./jwt";
import { issueToken } from "./api";
import { activityStore } from "./inactivity";
import {loadProfileLanguage} from "./locale";

export const AuthContext = createContext<AuthContextValue|null>(null);
type Hydration = {scope:string;signal?:AbortSignal;permissions:string[];ready:boolean};
const blank:Hydration = {scope:"",permissions:[],ready:false};
let request = 0;
const grantsSnapshot = () => JSON.stringify(tokenStore.getPermissions());

export function AuthProvider({children}:{children:ReactNode}) {
  const scope = useSyncExternalStore(tokenStore.subscribe,sessionScope);
  const lifetime = useSyncExternalStore(tokenStore.subscribe,sessionSignal);
  const token = useSyncExternalStore(tokenStore.subscribe,tokenStore.getAccessToken);
  const stored = useSyncExternalStore(tokenStore.subscribe,grantsSnapshot);
  const [hydration,setHydration] = useState<Hydration>(blank);
  const claims = decodeJwt(token);
  const active = !!scope && !!claims?.sub;
  const matching = hydration.scope === scope && hydration.signal===lifetime;
  const ready = active && matching && hydration.ready;
  const initializing = active && isTokenExpired(claims) && !matching;

  const refreshPermissions = useCallback(async () => {
    if (!scope || scope !== sessionScope()) return;
    const signal = sessionSignal();
    const ticket = ++request;
    setHydration({scope,signal,ready:false,permissions:[]});
    const permissions = await getMyPermissions().catch(() => []);
    if (signal.aborted || ticket !== request) return;
    tokenStore.setPermissions(permissions);
    setHydration({scope,signal,permissions,ready:true});
  },[scope]);

  useEffect(() => {
    const signal = sessionSignal();
    let stopped = false;
    async function restore() {
      const current = tokenStore.getAccessToken();
      const identity = decodeJwt(current);
      if (!scope) { if (current) tokenStore.clear(); return; }
      if (isTokenExpired(identity) && !identity?.act_sub) {
        try { await refreshAccessToken(); }
        catch (error) {
          if (!stopped && !signal.aborted && !isAbort(error)) tokenStore.clear();
          if (!isAbort(error)) return;
        }
      }
      if (stopped || signal.aborted) return;
      void loadProfileLanguage();
      await refreshPermissions();
    }
    void restore();
    return () => { stopped = true; };
  },[scope,refreshPermissions,lifetime]);

  const login:AuthContextValue["login"] = async input => {
    const signal = sessionSignal();
    const result = await issueToken(input);
    if (signal.aborted) throw aborted();
    const user = decodeJwt(result.accessToken);
    if (!user?.sub?.trim() || (user.tenant ?? input.tenant).trim().toLowerCase() === "root") {
      tokenStore.clear();
      throw new ApiRequestError(403,i18n.t("auth:demo.operatorOnly"),{status:403,detail:i18n.t("auth:demo.operatorOnly")});
    }
    activityStore.set(Date.now());
    establishSession(result.accessToken,result.refreshToken,user.tenant || input.tenant);
  };
  const beginImpersonation:AuthContextValue["beginImpersonation"] = async input => {
    const signal = sessionSignal();
    const result = await startImpersonation(input);
    if (!signal.aborted) tokenStore.beginImpersonation(result.accessToken,result.impersonatedTenantId);
  };
  async function stopImpersonation() {
    const signal = sessionSignal();
    const local = tokenStore.hasImpersonationStash();
    try {
      const result = await endImpersonation();
      if (signal.aborted) throw aborted();
      const original = decodeJwt(result?.accessToken);
      const signOut = !local || !original?.sub || !result.refreshToken || (original.tenant ?? claims?.act_tenant)?.toLowerCase() === "root";
      if (signOut) tokenStore.clear();
      else tokenStore.endImpersonationWithFreshTokens(result.accessToken,result.refreshToken);
      toast.success(i18n.t(signOut ? "impersonationBanner.toastEnded" : "impersonationBanner.toastReturned"));
      return {signedOut:signOut};
    } catch (error) {
      if (signal.aborted) throw error;
      const restored = local && tokenStore.restoreStashedActor();
      if (!restored) tokenStore.clear();
      toast.error(i18n.t("impersonationBanner.toastErrorTitle"),{description:i18n.t("impersonationBanner.toastErrorDesc")});
      return {signedOut:!restored};
    }
  }
  const cached = new Set<string>(JSON.parse(stored));
  const user = active ? {
    id:claims.sub!,email:claims.email?.trim() || undefined,name:claims.name?.trim() || claims.unique_name?.trim() || undefined,
    tenant:claims.tenant || tokenStore.getTenant() || undefined,
    permissions:ready ? hydration.permissions.filter(perm => cached.has(perm)) : [],
  } : null;
  return <AuthContext.Provider value={{
    user, isAuthenticated:active && !initializing, isInitializing:initializing,
    permissionsHydrated:ready,login,logout:tokenStore.clear,refreshPermissions,beginImpersonation,stopImpersonation,
    impersonation:claims?.act_sub ? {actorUserId:claims.act_sub,actorName:claims.act_name,actorTenant:claims.act_tenant} : null,
  }}>{children}</AuthContext.Provider>;
}
