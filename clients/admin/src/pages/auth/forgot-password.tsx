import { useState } from "react"
import { Link } from "react-router-dom"
import { requestPasswordReset } from "@/api/users"
import { AuthShell, useCultureLink } from "@/components/auth/auth-shell"
import { Entry, Failure } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { env } from "@/env"
import { useCommand } from "@/hooks/operations"
import { useLabels } from "@/lib/text"

export function ForgotPasswordPage() {
  const text = useLabels("auth")
  const link = useCultureLink()
  const [tenant, setTenant] = useState(env.defaultTenant)
  const [email, setEmail] = useState("")
  const send = useCommand(() => requestPasswordReset({ email: email.trim(), tenant: tenant.trim() }))
  return <AuthShell footer={<Link to={link("/login")}>{text("forgot.backToSignIn")}</Link>}>
    {send.isSuccess ? <div className="stack" role="status">
      <h1>{text("forgot.successTitleLead")} <em>{text("forgot.successTitleAccent")}</em></h1>
      <p>{text("forgot.successPre")} <bdi>{email}</bdi> {text("forgot.successMid")} <bdi>{tenant}</bdi>{text("forgot.successPost")}</p>
      <small>{text("forgot.tip1")}</small>
      <small>{text("forgot.tip2")}</small>
      <Button variant="outline" onClick={send.reset}>{text("forgot.tryDifferent")}</Button>
    </div> : <form onSubmit={e => { e.preventDefault(); send.mutate() }}>
      <header><h1>{text("forgot.titleLead")} <em>{text("forgot.titleAccent")}</em></h1>
        <p>{text("forgot.subtitle")}</p></header>
      <Entry id="tenant" value={tenant} onChange={e => setTenant(e.target.value)} autoComplete="organization"
        label={text("forgot.tenant")} placeholder={text("forgot.tenantPlaceholder")} disabled={send.isPending} required />
      <Entry id="email" type="email" value={email} onChange={e => setEmail(e.target.value)} autoComplete="email"
        label={text("forgot.email")} placeholder={text("forgot.emailPlaceholder")} disabled={send.isPending} required />
      {send.error && <Failure error={send.error} />}
      <Button type="submit" disabled={send.isPending}>{text(send.isPending ? "forgot.submitting" : "forgot.submit")}</Button>
    </form>}
  </AuthShell>
}
