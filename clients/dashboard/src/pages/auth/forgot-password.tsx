import {useState} from "react";
import {Link} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {authError,authLink} from "@/auth/links";
import {AuthHeadline,AuthShell} from "@/components/auth/auth-shell";
import {requestPasswordReset} from "@/api/identity";
import {Button} from "@/components/ui/button";
import {ErrorBand} from "@/components/list";
import {env} from "@/env";
export function ForgotPasswordPage() {
  const {t} = useTranslation("auth");
  const [email,setEmail] = useState("");
  const [tenant,setTenant] = useState(env.defaultTenant);
  const [busy,setBusy] = useState(false);
  const [sent,setSent] = useState(false);
  const [error,setError] = useState("");
  return <AuthShell footer={<Link to={authLink("/login")}>{t("forgot.backToSignIn")}</Link>}>
    {sent ? <div className="stack" role="status">
      <AuthHeadline lead={t("forgot.successLead")} accent={t("forgot.successAccent")}/>
      <p>{t("forgot.successPre")} <bdi>{email}</bdi> {t("forgot.successMid")} <bdi>{tenant}</bdi>{t("forgot.successPost")}</p>
      <small>{t("forgot.tip1")}</small><small>{t("forgot.tip2")}</small>
      <Button variant="outline" onClick={()=>setSent(false)}>{t("forgot.tryDifferent")}</Button>
    </div> : <form className="stack" onSubmit={async event=>{
      event.preventDefault();if (busy) return;setError("");setBusy(true);
      try {await requestPasswordReset({email:email.trim(),tenant:tenant.trim()});setSent(true);}
      catch(reason) {setError(authError(reason));} finally {setBusy(false);}
    }}>
      <AuthHeadline lead={t("forgot.titleLead")} accent={t("forgot.titleAccent")}/>
      <p>{t("forgot.subtitle")}</p>
      <label className="field">{t("forgot.tenant")}<input id="tenant" value={tenant} dir="ltr" required
        autoComplete="organization" disabled={busy} onChange={e=>setTenant(e.target.value)}/></label>
      <label className="field">{t("forgot.email")}<input id="email" value={email} type="email" dir="ltr" required
        placeholder={t("forgot.emailPlaceholder")} autoComplete="email" disabled={busy} onChange={e=>setEmail(e.target.value)}/></label>
      {error && <ErrorBand message={error}/>}
      <Button type="submit" disabled={busy || !email.trim() || !tenant.trim()}>{t(busy ? "forgot.submitting":"forgot.submit")}</Button>
    </form>}
  </AuthShell>;
}
