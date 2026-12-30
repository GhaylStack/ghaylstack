import {lazy,Suspense,useState} from "react";
import {useTranslation} from "react-i18next";
import {Link,Navigate,useLocation} from "react-router-dom";
import {ArrowRight,FlaskConical} from "lucide-react";
import {env} from "@/env";
import {useAuth} from "@/auth/use-auth";
import {consumeSignedOutReason} from "@/auth/inactivity";
import {isTwoFactorInvalidError,isTwoFactorRequiredError} from "@/auth/api";
import {authError,authLink,internalPath} from "@/auth/links";
import {tokenStore} from "@/auth/token-store";
import {AuthShell} from "@/components/auth/auth-shell";
import {TwoFactorStep} from "@/components/auth/two-factor-step";
import {Password} from "@/components/auth/password";
import {Button} from "@/components/ui/button";
import {Busy} from "@/components/shared";

declare const __GHAYL_LOCAL_SIGNIN__: boolean;

const Demo = import.meta.env.DEV && __GHAYL_LOCAL_SIGNIN__
  ? lazy(async () => ({default:(await import("@/components/auth/demo-accounts-dialog")).DemoAccountsDialog}))
  : null;

export function LoginPage() {
  const {t} = useTranslation("auth");
  const {login,isAuthenticated,isInitializing} = useAuth();
  const {state} = useLocation();
  const [notice] = useState(consumeSignedOutReason);
  const [tenant,setTenant] = useState(tokenStore.getTenant() || env.defaultTenant);
  const [email,setEmail] = useState("");
  const [password,setPassword] = useState("");
  const [code,setCode] = useState("");
  const [challenge,setChallenge] = useState(false);
  const [error,setError] = useState<string|null>(null);
  const [busy,setBusy] = useState(false);
  const [demo,setDemo] = useState(false);
  const valid = Boolean(tenant.trim() && email.trim() && password);
  async function submit(input = {tenant:tenant.trim(),email:email.trim(),password}) {
    if (busy) return;
    setBusy(true);
    setError(null);
    try {
      await login(challenge ? {...input,twoFactorCode:code} : input);
      setPassword("");
      setCode("");
    } catch (reason) {
      if (isTwoFactorRequiredError(reason)) { setChallenge(true);setCode(""); }
      else if (isTwoFactorInvalidError(reason)) {setCode("");setError(t("twoFactor.invalidCode"));}
      else setError(authError(reason));
    } finally { setBusy(false); }
  }
  if (isInitializing) return <Busy/>;
  if (isAuthenticated) return <Navigate replace to={internalPath(state?.from)}/>;
  return <AuthShell variant="login">
    {challenge ? <TwoFactorStep email={email} code={code} error={error} submitting={busy}
      onSubmit={()=>void submit()} onCodeChange={value=>{setCode(value);setError(null);}}
      onBack={()=>{setPassword("");setCode("");setChallenge(false);setError(null);}}/> :
    <form className="stack" aria-describedby={error ? "login-error" : undefined}
      onChange={()=>setError(null)} onSubmit={event=>{event.preventDefault();if(valid) void submit();}}>
      <div><h1>{t("login.title")}</h1><p>{t("login.subtitle")}</p></div>
      {notice==="inactivity" && <div role="status" className="notice">{t("login.inactivityNotice")}</div>}
      <label className="field" htmlFor="tenant">{t("login.tenant")}
        <input id="tenant" required dir="ltr" autoComplete="organization" value={tenant} aria-invalid={!!error}
          placeholder={t("login.tenantPlaceholder")} onChange={e=>setTenant(e.target.value)}/></label>
      <label className="field" htmlFor="email">{t("login.email")}
        <input id="email" required dir="ltr" type="email" autoComplete="username" value={email} aria-invalid={!!error}
          placeholder={t("login.emailPlaceholder")} onChange={e=>setEmail(e.target.value)}/></label>
      <Password id="password" label={t("login.password")} autoComplete="current-password" required value={password}
        placeholder={t("login.passwordPlaceholder")} onChange={e=>setPassword(e.target.value)} aria-invalid={!!error}
        extra={<Link to={authLink("/forgot-password")}>{t("login.forgot")}</Link>}/>
      {error && <div role="alert" className="notice error" id="login-error">{error}</div>}
      <Button size="lg" type="submit" disabled={!valid || busy}>{t(busy ? "login.submitting" : "login.submit")}<ArrowRight className="mirror"/></Button>
      {Demo && env.demoMode && <>
        <div className="ghayl-auth-demo"><Button variant="outline" disabled={busy} onClick={()=>setDemo(true)}><FlaskConical/>{t("login.demoButton")}</Button></div>
        {demo && <Suspense fallback={<Busy/>}><Demo open onOpenChange={setDemo} onPick={account=>{
          setDemo(false); setTenant(account.tenant); setPassword(account.password); setEmail(account.email);
          void submit({tenant:account.tenant,email:account.email,password:account.password});
        }}/></Suspense>}
      </>}
    </form>}
  </AuthShell>;
}
