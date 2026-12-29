import i18n from "i18next"
import { currentSession, tokenStore } from "@/auth/token-store"
import { env } from "@/env"

export type ApiError = {
    status: number;
    title?: string;
    detail?: string;
    errors?: Record<string, string[]> | string[];
    reason?: string;
    [key: string]: unknown;
};
type RequestInitEx = RequestInit & {
    skipAuth?: boolean;
    timeoutMs?: number;
    onResponse?: (response: Response) => void;
};

export class ApiRequestError extends Error {
  readonly status: number
  readonly problem?: ApiError
  constructor(status: number, message: string, problem?: ApiError) {
    super(message)
    this.name = "ApiRequestError"
    this.status = status
    this.problem = problem
  }
}

function messages(value: unknown): string[] {
  if (!value || typeof value !== "object") return []
  const groups = Array.isArray(value) ? value : Object.values(value)
  return groups.flat().filter((part): part is string => typeof part === "string" && !!part.trim())
}

export function describeError(err: unknown): string {
  const problem = err instanceof ApiRequestError ? err.problem : err as ApiError | undefined
  return messages(problem?.errors).join(" · ") ||
    [problem?.detail, problem?.title, problem?.message, err instanceof Error && err.message, err]
      .find((item): item is string => typeof item === "string" && !!item.trim()) || "HTTP error"
}

async function failed(response: Response) {
  const body = await response.json().catch(() => undefined)
  const problem: ApiError | undefined = body && typeof body === "object"
    ? { ...(Array.isArray(body) ? { errors: body } : body), status: response.status } : undefined
  const fallback = "HTTP " + response.status + (response.statusText ? " " + response.statusText : "")
  const error = new ApiRequestError(response.status, fallback, problem)
  error.message = describeError(error)
  return error
}

function language() {
  const locale = i18n.resolvedLanguage || i18n.language
  return /^ar(?:-|$)/i.test(locale || "") ? "ar-OM" : "en-US"
}

function getHeaders(init: RequestInitEx, token: string | null) {
  const headers = new Headers(init.headers)
  if (!headers.has("tenant")) headers.set("tenant", tokenStore.getTenant() || env.defaultTenant)
  if (!headers.has("Accept-Language")) headers.set("Accept-Language", language())
  if (!headers.has("Content-Type") && typeof init.body === "string") headers.set("Content-Type", "application/json")
  if (token) headers.set("Authorization", "Bearer " + token)
  else headers.delete("Authorization")
  return headers
}

async function attempt(path: string, init: RequestInitEx, token: string | null, session?: AbortSignal) {
  const { skipAuth, timeoutMs, onResponse, signal, ...request } = init
  void skipAuth
  void onResponse
  const signals = [AbortSignal.timeout(timeoutMs ?? 30000)]
  if (signal) signals.push(signal)
  if (session) signals.push(session)
  const combined = AbortSignal.any(signals)
  combined.throwIfAborted()
  const url = env.apiBase + (path.startsWith("/api/v1/") ? "" : "/api/v1") + path
  return fetch(url, { ...request, headers: getHeaders(init, token), signal: combined })
}

let rotating: { session: AbortSignal, promise: Promise<void> } | undefined

async function rotate(session: AbortSignal) {
  const token = tokenStore.getAccessToken()
  const refreshToken = tokenStore.getRefreshToken()
  if (!token || !refreshToken) throw new ApiRequestError(401, "HTTP 401")
  const result = await attempt("/identity/token/refresh", {
    method: "POST", body: JSON.stringify({ token, refreshToken }),
  }, null, session)
  if (!result.ok) throw await failed(result)
  const data = await result.json()
  session.throwIfAborted()
  if (token !== tokenStore.getAccessToken() || refreshToken !== tokenStore.getRefreshToken()) return
  if (typeof data?.token !== "string" || !data.token ||
      typeof data.refreshToken !== "string" || !data.refreshToken) throw new ApiRequestError(401, "HTTP 401")
  tokenStore.setTokens(data.token, data.refreshToken)
}

export function refreshAccessToken(): Promise<void> {
  const session = currentSession()
  if (rotating?.session === session) return rotating.promise
  const promise = rotate(session).finally(() => {
    if (rotating?.session === session) rotating = undefined
  })
  rotating = { session, promise }
  return promise
}

// Each caller can give up on a shared renewal independently. The renewal itself
// retains its own bounded lifetime for callers that still need the result.
function waitForRenewal(init: RequestInitEx) {
  const timeout = AbortSignal.timeout(init.timeoutMs ?? 30000)
  const signal = init.signal ? AbortSignal.any([init.signal, timeout]) : timeout
  signal.throwIfAborted()
  return new Promise<void>((resolve, reject) => {
    const cancel = () => reject(signal.reason)
    signal.addEventListener("abort", cancel, { once: true })
    void refreshAccessToken().then(resolve, reject).finally(() => signal.removeEventListener("abort", cancel))
  })
}

async function authorize(path: string, init: RequestInitEx) {
  if (!path.startsWith("/") || path.startsWith("//") || path.includes("\\")) throw new TypeError("Invalid API route")
  const session = init.skipAuth ? undefined : currentSession()
  const original = session ? tokenStore.getAccessToken() : null
  if (session && !original) {
    tokenStore.clear()
    throw new ApiRequestError(401, "HTTP 401")
  }
  let response = await attempt(path, init, original, session)
  session?.throwIfAborted()
  if (response.status === 401 && session && tokenStore.getRefreshToken()) {
    if (original === tokenStore.getAccessToken()) {
      try {
        await waitForRenewal(init)
      } catch (error) {
        const callerTimedOut = error instanceof DOMException && error.name === "TimeoutError" && init.timeoutMs != null
        if (!init.signal?.aborted && !callerTimedOut && !session.aborted && original === tokenStore.getAccessToken()) tokenStore.clear()
        throw error
      }
    }
    session.throwIfAborted()
    const renewed = tokenStore.getAccessToken()
    if (!renewed) throw new ApiRequestError(401, "HTTP 401")
    response = await attempt(path, init, renewed, session)
    session.throwIfAborted()
  }
  init.onResponse?.(response)
  if (!response.ok) {
    const error = await failed(response)
    if (response.status === 401 && session && !session.aborted) tokenStore.clear()
    throw error
  }
  return { response, session }
}

export async function apiBlob(path: string, init: RequestInitEx): Promise<Blob> {
  const { response, session } = await authorize(path, init)
  const file = await response.blob()
  session?.throwIfAborted()
  return file
}

export async function apiFetch<T = unknown>(path: string, init: RequestInitEx = {}): Promise<T> {
  const { response, session } = await authorize(path, init)
  if (response.status === 204 || !/\bjson\b/i.test(response.headers.get("Content-Type") || "")) {
    return undefined as T
  }
  const result = await response.json()
  session?.throwIfAborted()
  return result as T
}
