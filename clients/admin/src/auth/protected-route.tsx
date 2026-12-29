import { Navigate, Outlet, useLocation } from "react-router-dom"
import { LoadingRow } from "@/components/list"
import { useLabels } from "@/lib/text"
import { useAuth } from "./use-auth"
import { RouteGuard } from "./route-guard"

type ProtectedRouteProps = {
    permissions?: string[];
};

export function ProtectedRoute({ permissions = [] }: ProtectedRouteProps) {
  const { isAuthenticated, isInitializing, user } = useAuth()
  const { pathname, search } = useLocation()
  const text = useLabels()
  if (isInitializing) return <LoadingRow label={text("protectedRoute.restoring")} />
  if (!isAuthenticated) {
    const culture = new URLSearchParams(search).get("culture")
    return <Navigate to={culture ? "/login?culture=" + encodeURIComponent(culture) : "/login"}
      replace state={{ from: pathname }} />
  }
  return <RouteGuard key={JSON.stringify([user?.tenant, user?.id])} perms={permissions}><Outlet /></RouteGuard>
}
