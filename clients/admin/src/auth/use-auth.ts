import { useContext } from "react"
import { AuthContext } from "@/auth/auth-context"

export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) throw new Error("AuthProvider missing")
  return context
}

export function useGrants() {
  const { user, permissionsHydrated } = useAuth()
  return (...required: string[]) => permissionsHydrated && !!user && required.every(grant => user.permissions.includes(grant))
}
