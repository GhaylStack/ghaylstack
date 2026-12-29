import {Navigate,Outlet,useLocation} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {useAuth} from "./use-auth";
import {authLink} from "./links";
import {sessionScope} from "./token-store";
import {Busy} from "@/components/shared";
export function ProtectedRoute() {
  const {isAuthenticated,isInitializing,permissionsHydrated} = useAuth();
  const {t} = useTranslation();
  const location = useLocation();
  if (isInitializing || (isAuthenticated && !permissionsHydrated)) return <Busy text={t("session.restoring")}/>;
  return isAuthenticated ? <Outlet key={sessionScope()}/> :
    <Navigate replace to={authLink("/login")} state={{from:location.pathname+location.search}}/>;
}
