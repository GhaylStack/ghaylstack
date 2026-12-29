import {useState,useEffect} from "react";
import {Link,useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {authError,authLink} from "@/auth/links";
import {AuthHeadline,AuthShell} from "@/components/auth/auth-shell";
import {confirmEmail} from "@/api/identity";
import {Button} from "@/components/ui/button";
import {ErrorBand} from "@/components/list";
export function ConfirmEmailPage() {
  const {t} = useTranslation("auth");
  const [params] = useSearchParams();
  const userId=params.get("userId"),code=params.get("code"),tenant=params.get("tenant");
  const [attempt,retry] = useState(0);
  const [result,setResult] = useState<{ok:boolean;message?:string}>();
  useEffect(()=>{
    if (!userId || !code || !tenant) return;
    let current = true;
    void confirmEmail({userId,code,tenant}).then(
      message=>{if(current) setResult({ok:true,message});},
      reason=>{if(current) setResult({ok:false,message:authError(reason)});},
    );
    return ()=>{current=false;};
  },[userId,code,tenant,attempt]);
  const malformed = !userId || !code || !tenant;
  const state = malformed ? "error" : !result ? "verifying" : result.ok ? "success" : "error";
  return <AuthShell>
    <AuthHeadline lead={t("confirm."+state+"Lead")} accent={t("confirm."+state+"Accent")} trail={state==="error" ? t("confirm.errorTrail"):""}/>
    {state==="error" ? <>
      <ErrorBand message={malformed ? t("confirm.malformed") : result?.message ?? t("confirm.errorHint")}/>
      {!malformed && <Button onClick={()=>{setResult(undefined);retry(n=>n+1);}}>{t("common:routeError.reload")}</Button>}
      <Link to={authLink("/forgot-password")}>{t("confirm.resetInstead")}</Link>
    </> : <p role="status">{result ? result.message || t("confirm.successFallback") : t("confirm.verifyingBody")}</p>}
    <Link to={authLink("/login")}>{t(result?.ok ? "confirm.continueSignIn":"confirm.backToSignIn")}</Link>
  </AuthShell>;
}
