import {useTranslation} from "react-i18next";
import {useLocation,useNavigate} from "react-router-dom";
import {useAuth} from "@/auth/use-auth";
import {AuthShell} from "@/components/auth/auth-shell";
import {Button} from "@/components/ui/button";
export function ImpersonationEndedPage(){
  const {t} = useTranslation();
  const {logout} = useAuth();
  const navigate = useNavigate();
  const {state} = useLocation();
  return <AuthShell>
    <h1>{t("impersonationEnded.title")}</h1>
    <p>{t("impersonationEnded.body")}</p>
    {typeof state?.reason === "string" && <div role="alert" className="notice"><bdi>{state.reason}</bdi></div>}
    <Button onClick={()=>{logout();void navigate("/login",{replace:true});}}>{t("backToSignIn")}</Button>
  </AuthShell>;
}
