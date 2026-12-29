import {useState} from "react";
import {Link,useSearchParams,useNavigate} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {authError,authLink} from "@/auth/links";
import {strength} from "@/auth/strength";
import {AuthHeadline,AuthShell} from "@/components/auth/auth-shell";
import {Password} from "@/components/auth/password";
import {resetPassword} from "@/api/identity";
import {Button} from "@/components/ui/button";
import {ErrorBand} from "@/components/list";
export function ResetPasswordPage() {
  const {t} = useTranslation("auth");
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const token = params.get("token"), email = params.get("email"), tenant = params.get("tenant");
  const [password,setPassword] = useState("");
  const [repeat,setRepeat] = useState("");
  const [busy,setBusy] = useState(false);
  const [error,setError] = useState("");
  const back = <Link to={authLink("/login")}>{t("reset.backToSignIn")}</Link>;
  if(!token || !email || !tenant) return <AuthShell footer={back}>
    <AuthHeadline lead={t("reset.incompleteLead")} accent={t("reset.incompleteAccent")}/>
    <p>{t("reset.incompletePre")} {["email","token","tenant"].map(field=>t("reset.field"+field[0].toUpperCase()+field.slice(1))).join(" / ")}</p>
    <p>{t("reset.incompletePost")}</p><Link to={authLink("/forgot-password")}>{t("reset.requestNewLink")}</Link>
  </AuthShell>;
  const valid = password.length >= 8 && password===repeat;
  return <AuthShell footer={back}>
    <AuthHeadline lead={t("reset.titleLead")} accent={t("reset.titleAccent")}/>
    <p>{t("reset.subtitlePre")} <bdi>{email}</bdi> {t("reset.subtitleMid")} <bdi>{tenant}</bdi>{t("reset.subtitlePost")}</p>
    <form className="stack" onChange={()=>setError("")} onSubmit={async event=>{
      event.preventDefault();if (!valid || busy) return;setBusy(true);
      try {
        await resetPassword({token,email,tenant,password});
        toast.success(t("reset.toastTitle"),{description:t("reset.toastDesc")});
        void navigate(authLink("/login"),{replace:true});
      } catch(reason) {setError(authError(reason));} finally {setBusy(false);}
    }}>
      <Password id="password" label={t("reset.newPassword")} autoComplete="new-password" value={password} required minLength={8}
        placeholder={t("reset.newPasswordPlaceholder")} onChange={e=>setPassword(e.target.value)}/>
      {password && <small role="status"><strong>{t("reset.strength_"+strength(password))}</strong> {password.length < 8 && t("reset.errTooShort")}</small>}
      <Password id="confirmPassword" label={t("reset.confirmPassword")} autoComplete="new-password" value={repeat} required minLength={8}
        placeholder={t("reset.confirmPasswordPlaceholder")} onChange={e=>setRepeat(e.target.value)}/>
      {repeat && <small role="status">{t(password===repeat ? "reset.matches":"reset.notMatchYet")}</small>}
      {error && <ErrorBand message={error}/>}
      <Button type="submit" disabled={busy || !valid}>{t(busy ? "reset.submitting":"reset.submit")}</Button>
    </form>
  </AuthShell>;
}
