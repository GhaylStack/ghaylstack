import { createContext, useCallback, useContext, useEffect, useEffectEvent, useMemo, useState, type ReactNode } from "react"
import { HubConnectionBuilder, HttpTransportType, LogLevel } from "@microsoft/signalr"
import { useAuth } from "@/auth/use-auth"
import { currentSession, tokenStore } from "@/auth/token-store"
import { env } from "@/env"

export type RealtimeStatus = "idle" | "connecting" | "connected" | "reconnecting" | "error";
type RealtimeContextValue = {
    status: RealtimeStatus;
    on: <T = unknown>(event: string, handler: (payload: T) => void) => () => void;
};

const realtime = createContext<RealtimeContextValue | null>(null)
type Callback = (payload: unknown) => void

export function RealtimeProvider({ children }: { children: ReactNode }) {
  const { isAuthenticated, user } = useAuth()
  const [status, setStatus] = useState<RealtimeStatus>("idle")
  const scope = currentSession()
  const tenant = user?.tenant

  const hub = useMemo(() => {
    if (!isAuthenticated) return null
    return new HubConnectionBuilder()
      .withUrl(env.apiBase + "/realtime/hub", {
        accessTokenFactory: () => scope.aborted ? "" : tokenStore.getAccessToken() ?? "",
        headers: tenant ? { tenant } : {},
        transport: HttpTransportType.WebSockets | HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling,
      })
      .configureLogging(LogLevel.None)
      .withAutomaticReconnect([2000, 5000, 10000, 30000])
      .build()
  }, [isAuthenticated, scope, tenant])

  useEffect(() => {
    if (!hub) return
    let retry: number | undefined
    let closed = false
    const active = () => !closed && !scope.aborted
    function restart() {
      if (!active()) return
      setStatus("error")
      window.clearTimeout(retry)
      retry = window.setTimeout(start, 5000)
    }
    function start() {
      if (!active()) return
      setStatus("connecting")
      void hub!.start().then(() => { if (active()) setStatus("connected") }, restart)
    }
    hub.onclose(restart)
    hub.onreconnecting(() => { if (active()) setStatus("reconnecting") })
    hub.onreconnected(() => { if (active()) setStatus("connected") })
    queueMicrotask(start)

    function stop() {
      closed = true
      window.clearTimeout(retry)
      void hub?.stop().catch(() => undefined)
    }
    scope.addEventListener("abort", stop, { once: true })
    return () => {
      scope.removeEventListener("abort", stop)
      if (!closed) stop()
    }
  }, [hub, scope])

  const on = useCallback<RealtimeContextValue["on"]>((event, handler) => {
    const listener: Callback = data => { if (!scope.aborted) (handler as Callback)(data) }
    hub?.on(event, listener)
    return () => { hub?.off(event, listener) }
  }, [hub, scope])

  return <realtime.Provider value={{ status: hub ? status : "idle", on }}>{children}</realtime.Provider>
}

export function useRealtime() {
  const value = useContext(realtime)
  if (!value) throw new Error("RealtimeProvider missing")
  return value
}

export function useRealtimeEvent<T = unknown>(event: string, handler: (payload: T) => void, deps?: ReadonlyArray<unknown>) {
  const { on } = useRealtime()
  const receive = useEffectEvent(handler)
  // The effect event always calls the latest handler with its latest dependencies.
  void deps
  useEffect(() => on<T>(event, value => receive(value)), [event, on])
}
