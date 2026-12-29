import {useState} from "react";
import {useTranslation} from "react-i18next";
import {useAuth} from "@/auth/use-auth";
import {Button} from "../ui/button";
export function ImpersonationBanner() {
  const {t} = useTranslation();
  const {impersonation,user,stopImpersonation} = useAuth();
  const [ending,setEnding] = useState(false);
  if (!impersonation) return null;
  return <div className="notice warning" role="status">
    <span>{t("impersonationBanner.impersonating")} <bdi>{user?.name || user?.email || user?.id}</bdi>
      {" · "}{t("impersonationBanner.operator")} <bdi>{impersonation.actorName || impersonation.actorUserId}</bdi>
      {impersonation.actorTenant && impersonation.actorTenant !== user?.tenant && <>{" · "}{t("impersonationBanner.crossTenant")}</>}
    </span>
    <Button variant="outline" className="push" disabled={ending} onClick={()=>{
      setEnding(true);void stopImpersonation().catch(()=>{ /* Session changed during the request. */ }).finally(()=>setEnding(false));
    }}>{t(ending ? "impersonationBanner.ending":"impersonationBanner.end")}</Button>
  </div>;
}
