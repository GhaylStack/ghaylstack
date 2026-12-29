import type { ReactNode } from "react"
import { ForbiddenView } from "@/components/forbidden-view"
import { LoadingRow } from "@/components/list"
import { useLabels } from "@/lib/text"
import { useAuth } from "./use-auth"

type RouteGuardProps = {
    perms: readonly string[];
    children: ReactNode;
};

export function RouteGuard({ perms, children }: RouteGuardProps) {
  const { user, permissionsHydrated } = useAuth()
  const text = useLabels()
  if (perms.length && !permissionsHydrated) return <LoadingRow label={text("routeGuard.resolving")} />
  const missing = perms.filter(permission => !user?.permissions.includes(permission))
  return missing.length ? <ForbiddenView missing={missing} /> : <>{children}</>
}
