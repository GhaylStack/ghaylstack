import { useCallback } from "react"
import { markSignedOut } from "@/auth/inactivity"
import { useAuth } from "@/auth/use-auth"
import { useInactivityTimeout } from "@/auth/use-inactivity-timeout"
import { env } from "@/env"
import { InactivityDialog } from "./inactivity-dialog"

export function InactivityGuard() {
  const { isAuthenticated, logout } = useAuth()

  const onExpire = useCallback(() => {
    markSignedOut("inactivity")
    logout()
  }, [logout])

  const { phase, secondsLeft, dismiss } = useInactivityTimeout({
    enabled: isAuthenticated,
    idleMs: env.inactivityIdleMs,
    warningMs: env.inactivityWarningMs,
    onExpire,
  })

  return (
    <InactivityDialog
      open={isAuthenticated && phase === "warning"}
      secondsLeft={secondsLeft}
      totalSeconds={Math.ceil(env.inactivityWarningMs / 1000)}
      onStay={dismiss}
      onSignOut={logout}
    />
  )
}
