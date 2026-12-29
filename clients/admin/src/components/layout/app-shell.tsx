import { useEffect, useRef } from "react"
import { toast } from "sonner"
import { currentSession } from "@/auth/token-store"
import { Outlet, useLocation, useNavigation } from "react-router-dom"
import { useLabels } from "@/lib/text"
import { InactivityGuard } from "@/components/auth/inactivity-guard"
import { RealtimeProvider } from "@/realtime/realtime-context"
import { Sidebar } from "./sidebar"
import { Topbar } from "./topbar"
import { MobileNavProvider, MobileNavRoot } from "./mobile-nav"

export function AppShell() {
  const text = useLabels()
  const { pathname } = useLocation()
  const { state } = useNavigation()
  const main = useRef<HTMLElement>(null)
  useEffect(() => {
    const session = currentSession()
    const dismiss = () => { toast.dismiss() }
    session.addEventListener("abort", dismiss, { once: true })
    return () => session.removeEventListener("abort", dismiss)
  }, [])
  useEffect(() => {
    main.current?.focus({ preventScroll: true })
    window.scrollTo(0, 0)
  }, [pathname])
  return <RealtimeProvider>
    <MobileNavProvider>
      <a className="skip" href="#main">{text("shell.skipToContent")}</a>
      <div className="workspace">
        <Sidebar />
        <div className="desk">
          <Topbar />
          {state !== "idle" && <div role="status" className="busy-bar" aria-label={text("shell.loading")} />}
          <main id="main" ref={main} className="content stack" tabIndex={-1} aria-busy={state !== "idle"}>
            <Outlet />
          </main>
        </div>
      </div>
      <MobileNavRoot />
      <InactivityGuard />
    </MobileNavProvider>
  </RealtimeProvider>
}
