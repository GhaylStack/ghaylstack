import { useEffect, useRef, useState } from "react"
import { Link, useSearchParams } from "react-router-dom"
import { confirmEmail } from "@/api/users"
import { AuthShell, useCultureLink } from "@/components/auth/auth-shell"
import { Failure } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { useLabels } from "@/lib/text"

export function ConfirmEmailPage() {
  const [params] = useSearchParams()
  return <Confirmation key={params.toString()} params={params} />
}

function Confirmation({ params }: { params: URLSearchParams }) {
  const text = useLabels("auth")
  const common = useLabels()
  const link = useCultureLink()
  const [error, setError] = useState<unknown>()
  const [success, setSuccess] = useState<string>()
  const [attempt, retry] = useState(0)
  const request = useRef<Promise<string> | null>(null)
  const userId = params.get("userId") ?? ""
  const code = params.get("code") ?? ""
  const tenant = params.get("tenant") ?? ""
  const valid = [userId, code, tenant].every(field => field.trim())
  useEffect(() => {
    if (!valid) return
    let open = true
    request.current ??= confirmEmail({ userId, code, tenant })
    void request.current.then(message => {
      if (open) setSuccess(message || "")
    }, reason => { if (open) setError(reason) })
    return () => { open = false }
  }, [attempt, userId, code, tenant, valid])

  return <AuthShell footer={<Link to={link("/login")}>{text("confirm.backToSignIn")}</Link>}>
    {!valid || error ? <div className="stack">
      <h1>{text("confirm.errorTitleLead")} <em>{text("confirm.errorTitleAccent")}</em> {text("confirm.errorTitleTrail")}</h1>
      {valid ? <>
        <Failure error={error} />
        <p>{text("confirm.errorHint")}</p>
        <Button onClick={() => { setError(undefined); request.current = null; retry(attempt + 1) }}>{common("routeError.reload")}</Button>
      </> : <p role="alert">{text("confirm.malformed")}</p>}
      <Link to={link("/forgot-password")}>{text("confirm.resetInstead")}</Link>
    </div> : success !== undefined ? <div className="stack" role="status">
      <h1>{text("confirm.successTitleLead")} <em>{text("confirm.successTitleAccent")}</em></h1>
      <p>{success || text("confirm.successFallback")}</p>
      <Button asChild><Link to={link("/login")}>{text("confirm.continueSignIn")}</Link></Button>
    </div> : <div role="status">
      <h1>{text("confirm.verifyingTitleLead")} <em>{text("confirm.verifyingTitleAccent")}</em></h1>
      <p>{text("confirm.verifyingBody")}</p>
    </div>}
  </AuthShell>
}
