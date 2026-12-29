import { useAuth } from "@/auth/use-auth"
import { markSignedOut } from "@/auth/inactivity"
import { useInactivityTimeout } from "@/auth/use-inactivity-timeout"
import { env } from "@/env"
import { InactivityDialog } from "./inactivity-dialog"

export function InactivityGuard() {
  const { isAuthenticated, logout } = useAuth()
  const warningMs = env.inactivityWarningMs
  const { phase, secondsLeft, dismiss } = useInactivityTimeout({
    enabled: isAuthenticated, idleMs: env.inactivityIdleMs, warningMs,
    onExpire() { markSignedOut("inactivity"); logout() },
  })
  return <InactivityDialog open={isAuthenticated && phase === "warning"} secondsLeft={secondsLeft}
    totalSeconds={Math.ceil(warningMs / 1000)} onStay={dismiss} onSignOut={logout} />
}
