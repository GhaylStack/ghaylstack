import { lazy, Suspense, useState } from "react"
import { Building2, Mail, LockKeyhole, ArrowRight } from "lucide-react"
import { Link, Navigate, useLocation } from "react-router-dom"
import { useAuth } from "@/auth/use-auth"
import { consumeSignedOutReason } from "@/auth/inactivity"
import { isTwoFactorInvalidError, isTwoFactorRequiredError } from "@/auth/api"
import { AuthShell, useCultureLink } from "@/components/auth/auth-shell"
import { TwoFactorStep } from "@/components/auth/two-factor-step"
import { LoadingRow } from "@/components/list"
import { Entry } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { env } from "@/env"
import { ApiRequestError, describeError } from "@/lib/api-client"
import { useLabels } from "@/lib/text"

declare const __GHAYL_LOCAL_SIGNIN__: boolean

const DemoDialog = import.meta.env.DEV && __GHAYL_LOCAL_SIGNIN__
  ? lazy(() => import("@/components/auth/demo-accounts-dialog").then(module => ({ default: module.DemoAccountsDialog })))
  : null

type Credentials = { tenant: string, email: string, password: string }
export function LoginPage() {
  const { login, isAuthenticated, isInitializing } = useAuth()
  const text = useLabels("auth")
  const common = useLabels()
  const { state } = useLocation()
  const link = useCultureLink()
  const [tenant, setTenant] = useState(env.defaultTenant)
  const [email, setEmail] = useState("")
  const [password, setPassword] = useState("")
  const [verification, setVerification] = useState<Credentials>()
  const [code, setCode] = useState("")
  const [demo, setDemo] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const [reason] = useState(consumeSignedOutReason)
  if (isInitializing) return <LoadingRow label={common("protectedRoute.restoring")} />
  if (isAuthenticated) {
    const from: unknown = state?.from?.pathname ?? state?.from
    const target = typeof from === "string" && /^\/(?![/\\])[^?#\\]*$/.test(from) && from !== "/login" ? from : "/"
    return <Navigate to={link(target)} replace />
  }

  async function signIn(input: Credentials, twoFactorCode?: string) {
    if (submitting) return
    setError(null)
    setSubmitting(true)
    const credentials = { email: input.email.trim(), tenant: input.tenant.trim(), password: input.password }
    try {
      await login({ ...credentials, twoFactorCode })
    } catch (failure) {
      if (isTwoFactorRequiredError(failure)) {
        setVerification(credentials)
        setPassword("")
      } else if (isTwoFactorInvalidError(failure)) {
        setCode("")
        setError(text("twoFactor.invalidCode"))
        document.getElementById("twoFactorCode")?.focus()
      } else {
        const problem = failure instanceof ApiRequestError && failure.problem
        setError(problem && (problem.title || problem.detail || problem.errors)
          ? describeError(failure) : text("login.errorFallback"))
      }
    } finally {
      setSubmitting(false)
    }
  }

  return <AuthShell variant="login" showBuildLabel>
    {verification ? <TwoFactorStep email={verification.email} code={code} onCodeChange={setCode}
      submitting={submitting} onSubmit={() => void signIn(verification, code)} error={error}
      onBack={() => { setVerification(undefined); setPassword(""); setCode(""); setError(null) }} /> :
      <form onSubmit={e => { e.preventDefault(); void signIn({ tenant, email, password }) }}
        aria-describedby={error ? "login-error" : undefined} aria-busy={submitting}>
        <header><h1>{text("login.title")}</h1><p>{text("login.subtitle")}</p></header>
        {reason === "inactivity" && <p role="status">{text("login.inactivityNotice")}</p>}
        <Entry label={text("login.tenant")} id="tenant" name="tenant" leading={<Building2 size={17} />}
          value={tenant} onChange={e => setTenant(e.target.value)} autoComplete="organization"
          required aria-invalid={!!error} placeholder={text("login.tenantPlaceholder")} />
        <Entry label={text("login.email")} id="email" name="email" leading={<Mail size={17} />} type="email"
          value={email} onChange={e => setEmail(e.target.value)} autoComplete="username"
          required aria-invalid={!!error} placeholder={text("login.emailPlaceholder")} />
        <div className="password-block">
          <Entry label={text("login.password")} id="password" name="password" leading={<LockKeyhole size={17} />}
            type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password"
            required aria-invalid={!!error} placeholder={text("login.passwordPlaceholder")} />
          <Link to={link("/forgot-password")}>{text("login.forgot")}</Link>
        </div>
        {error && <div id="login-error" role="alert">{error}</div>}
        <Button type="submit" size="lg" disabled={submitting}>
          {text(submitting ? "login.submitting" : "login.submit")}<ArrowRight className="mirror" size={17} />
        </Button>
        {DemoDialog && <div className="ghayl-auth-demo">
          <Button variant="outline" disabled={submitting} onClick={() => setDemo(true)}>
            {text("login.demoButton")}
          </Button>
        </div>}
      </form>}
    {DemoDialog && demo && <Suspense fallback={null}>
      <DemoDialog open={demo} onOpenChange={setDemo} onPick={item => {
        setDemo(false)
        setEmail(item.email)
        setTenant(item.tenant)
        void signIn(item)
      }} />
    </Suspense>}
  </AuthShell>
}
