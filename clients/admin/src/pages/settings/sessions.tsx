import { SessionPanel } from "@/components/sessions/user-sessions-card"
import { RouteGuard } from "@/auth/route-guard"
import { IdentityPermissions } from "@/lib/permissions"

export function SessionsSettings() {
  return <RouteGuard perms={[IdentityPermissions.Sessions.View]}><SessionPanel /></RouteGuard>
}
