import { useState } from "react"
import { Link, useNavigate, useSearchParams } from "react-router-dom"
import { toast } from "sonner"
import { resetPassword } from "@/api/users"
import { AuthShell, useCultureLink } from "@/components/auth/auth-shell"
import { Entry, Failure } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { useCommand } from "@/hooks/operations"
import { useLabels } from "@/lib/text"

function grade(value: string) {
  const score = [/[a-z]/, /[A-Z]/, /\d/, /[^a-zA-Z0-9]/, /.{12}/].filter(pattern => pattern.test(value)).length
  return value.length < 8 || score <= 2 ? "weak" : score === 3 ? "fair" : "strong"
}

export function ResetPasswordPage() {
  const text = useLabels("auth")
  const link = useCultureLink()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const email = params.get("email") ?? ""
  const tenant = params.get("tenant") ?? ""
  const token = params.get("token") ?? ""
  const [password, setPassword] = useState("")
  const [confirm, setConfirm] = useState("")
  const ready = password.length >= 8 && password === confirm
  const update = useCommand(() => resetPassword({ email, tenant, token, password }), [], () => {
    toast.success(text("reset.toastTitle"), { description: text("reset.toastDesc") })
    navigate(link("/login"), { replace: true })
  })
  return <AuthShell footer={<Link to={link("/login")}>{text("reset.backToSignIn")}</Link>}>
    {![email, tenant, token].every(field => field.trim()) ? <div className="stack" role="alert">
      <h1>{text("reset.incompleteTitleLead")} <em>{text("reset.incompleteTitleAccent")}</em></h1>
      <p>{text("reset.incompletePre")} {text("reset.fieldEmail")}, {text("reset.fieldTenant")} {text("reset.or")} {text("reset.fieldToken")}. {text("reset.incompletePost")}</p>
      <Link to={link("/forgot-password")}>{text("reset.requestNewLink")}</Link>
    </div> : <form onSubmit={event => { event.preventDefault(); if (ready) update.mutate() }}>
      <header>
        <h1>{text("reset.titleLead")} <em>{text("reset.titleAccent")}</em></h1>
        <p>{text("reset.subtitlePre")} <bdi>{email}</bdi> {text("reset.subtitleMid")} <bdi>{tenant}</bdi>{text("reset.subtitlePost")}</p>
      </header>
      <Entry id="password" type="password" autoComplete="new-password" minLength={8} required label={text("reset.newPassword")}
        placeholder={text("reset.newPasswordPlaceholder")} value={password} onChange={e => setPassword(e.target.value)}
        hint={password && <span aria-live="polite" data-strength={grade(password)}>{text("reset.strength_" + grade(password))}</span>} />
      <Entry id="confirmPassword" type="password" autoComplete="new-password" required label={text("reset.confirmPassword")}
        placeholder={text("reset.confirmPasswordPlaceholder")} value={confirm} onChange={e => setConfirm(e.target.value)}
        hint={confirm && <span aria-live="polite">{text(password === confirm ? "reset.matches" : "reset.notMatchYet")}</span>} />
      {update.error && <><Failure error={update.error} /><Link to={link("/forgot-password")}>{text("reset.requestNewLink")}</Link></>}
      <Button type="submit" disabled={!ready || update.isPending}>{text(update.isPending ? "reset.submitting" : "reset.submit")}</Button>
    </form>}
  </AuthShell>
}
