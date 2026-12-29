import {useContext} from "react";
import {AuthContext} from "./auth-context";
export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) throw new Error("Missing AuthProvider");
  return value;
}
export function useAccess() {
  const {user,permissionsHydrated} = useAuth();
  return (permission:string) => permissionsHydrated && !!user?.permissions.includes(
    permission.startsWith("Permissions.") ? permission : "Permissions."+permission);
}
