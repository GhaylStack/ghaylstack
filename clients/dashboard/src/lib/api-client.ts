export type ApiError = {
    status: number;
    title?: string;
    detail?: string;
    errors?: Record<string, string[]> | string[];
    code?: string;
    reason?: string;
    [key: string]: unknown;
};
type RequestInitEx = RequestInit & {
    skipAuth?: boolean;
    timeoutMs?: number;
    responseType?: "blob";
    onResponse?: (response: Response) => void;
};

import { sessionScope,sessionSignal,tokenStore } from "@/auth/token-store";
import { decodeJwt } from "@/auth/jwt";
import { env } from "@/env";
import { activeLanguage,supportedLanguage } from "@/i18n";

export class ApiRequestError extends Error {
  readonly status: number;
  readonly problem?: ApiError;
  constructor(status:number,message:string,problem?:ApiError) {
    super(message);
    this.name = "ApiRequestError";
    this.status = status;
    this.problem = problem;
  }
}
export function isTenantDeactivatedError(error:unknown) {
  return error instanceof ApiRequestError && error.status === 403 && error.problem?.code === "Multitenancy.TenantDeactivated";
}
export function isImpersonationRevokedError(error:unknown) {
  return error instanceof ApiRequestError && error.status === 401 && !!decodeJwt(tokenStore.getAccessToken())?.act_sub;
}
export function explainProblem(status:number, problem?:ApiError) {
  const errors = problem?.errors;
  const messages = (Array.isArray(errors) ? errors : errors && typeof errors === "object"
    ? Object.values(errors).flat() : []).filter((value):value is string => typeof value === "string" && !!value.trim());
  if (messages.length) return messages.join("\n");
  const reason = [problem?.reason,problem?.detail,problem?.title,problem?.message]
    .find(value => typeof value === "string" && value.trim());
  return [status,reason].filter(Boolean).join(" · ");
}
export function boundedRequest(signals:(AbortSignal|null|undefined)[], timeoutMs:number) {
  const clock = new AbortController();
  const timer = setTimeout(() => clock.abort(new DOMException("Request timed out","TimeoutError")),timeoutMs);
  return {
    signal:AbortSignal.any([clock.signal,...signals.filter((s):s is AbortSignal => Boolean(s))]),
    stop:() => clearTimeout(timer),
  };
}
export const aborted = () => new DOMException("Session changed","AbortError");
export const isAbort = (error:unknown) => error instanceof Error && error.name === "AbortError";
export function assertScope(scope:string) {
  if (scope !== sessionScope()) throw aborted();
}

const refreshing = new Map<string, Promise<void>>();
export function refreshAccessToken(): Promise<void> {
  const refreshToken = tokenStore.getRefreshToken();
  const token = tokenStore.getAccessToken();
  const scope = sessionScope();
  if (!refreshToken || !token) return Promise.reject(new ApiRequestError(401,"401"));
  const key = JSON.stringify([scope,refreshToken,token]);
  const existing = refreshing.get(key);
  if (existing) return existing;
  function verify() {
    assertScope(scope);
    if (refreshToken !== tokenStore.getRefreshToken() || token !== tokenStore.getAccessToken()) throw aborted();
  }
  const job = apiFetch<{token:string;refreshToken:string}>("/identity/token/refresh", {
    method:"POST", skipAuth:true, body:JSON.stringify({token,refreshToken}), signal:sessionSignal(),
  }).then(result => {
    verify();
    if (!result?.token || !result.refreshToken) throw new ApiRequestError(401,"401");
    if (sessionScope(result.token) !== scope) throw aborted();
    tokenStore.setTokens(result.token,result.refreshToken);
  }, error => { verify(); throw error; }).finally(() => refreshing.delete(key));
  refreshing.set(key,job);
  return job;
}

async function readProblem(response:Response) {
  let problem:ApiError|undefined;
  try {
    const value = await response.json();
    if (value && typeof value === "object") {
      problem = Array.isArray(value) ? {status:response.status,errors:value} : {...value,status:response.status};
    }
  } catch (error) { if (isAbort(error)) throw error; }
  return new ApiRequestError(response.status,explainProblem(response.status,problem),problem);
}

async function waitForRotation(signal:AbortSignal) {
  let cancel:()=>void = () => {};
  const canceled = new Promise<never>((_,reject) => {
    cancel = () => reject(signal.reason);
    signal.addEventListener("abort",cancel,{once:true});
  });
  try { signal.throwIfAborted(); await Promise.race([refreshAccessToken(),canceled]); }
  finally { signal.removeEventListener("abort",cancel); }
}

export async function apiFetch<T = unknown>(path:string, init:RequestInitEx = {}):Promise<T> {
  const {skipAuth=false,timeoutMs=30_000,onResponse,responseType,...options} = init;
  const scope = sessionScope();
  const lifecycle = skipAuth ? null : sessionSignal();
  const headers = new Headers(options.headers);
  if (!headers.has("tenant")) {
    const tenant = tokenStore.getTenant() || decodeJwt(tokenStore.getAccessToken())?.tenant || env.defaultTenant;
    headers.set("tenant",tenant);
  }
  headers.set("Accept-Language",supportedLanguage(headers.get("Accept-Language")) || activeLanguage());
  if (!headers.has("Accept")) headers.set("Accept","application/json");
  if (!headers.has("Content-Type") && typeof options.body === "string") headers.set("Content-Type","application/json");
  if (skipAuth) headers.delete("Authorization");
  const url = env.apiBase+"/api/v1/"+path.replace(/^\/+/, "");
  for (let attempt=0; ; attempt++) {
    const {signal,stop} = boundedRequest([options.signal,lifecycle],timeoutMs);
    try {
      signal.throwIfAborted();
      const token = tokenStore.getAccessToken();
      if (!skipAuth) {
        assertScope(scope);
        if (!token) { tokenStore.clear(); throw new ApiRequestError(401,"401"); }
        headers.set("Authorization","Bearer "+token);
      }
      const response = await fetch(url,{...options,headers,signal,redirect:"error",credentials:"omit"});
      signal.throwIfAborted();
      if (!skipAuth) assertScope(scope);
      const acting = !skipAuth && !!decodeJwt(token)?.act_sub;
      if (!skipAuth && !acting && response.status === 401 && attempt === 0 && tokenStore.getRefreshToken()) {
        if (token === tokenStore.getAccessToken()) {
          try { await waitForRotation(signal); }
          catch (error) {
            if (!signal.aborted && !isAbort(error) && scope === sessionScope() && token === tokenStore.getAccessToken()) tokenStore.clear();
            throw error;
          }
        }
        signal.throwIfAborted();
        assertScope(scope);
        continue;
      }
      onResponse?.(response);
      if (!response.ok) {
        const failure = await readProblem(response);
        signal.throwIfAborted();
        if (!skipAuth) {
          assertScope(scope);
          // The explicit end flow owns rollback to any saved actor session.
          if (acting && response.status===401 && path==="/identity/impersonation/end") throw failure;
          if (isTenantDeactivatedError(failure) || isImpersonationRevokedError(failure)) {
            window.dispatchEvent(new CustomEvent("dashboard:access-denied",{detail:failure}));
          } else if (response.status === 401 && token === tokenStore.getAccessToken()) tokenStore.clear();
        }
        throw failure;
      }
      const data = responseType === "blob" ? await response.blob()
        : response.status !== 204 && response.headers.get("content-type")?.toLowerCase().includes("json")
          ? await response.json() : undefined;
      signal.throwIfAborted();
      if (!skipAuth) assertScope(scope);
      return data as T;
    } finally { stop(); }
  }
}
