import { Button } from "@/components/ui/button"
import { Entry } from "@/components/controls"
import { latinDigits } from "@/lib/regional"
import { useLabels } from "@/lib/text"

type TwoFactorStepProps = {
    email: string;
    code: string;
    onCodeChange: (code: string) => void;
    onSubmit: () => void;
    onBack: () => void;
    submitting: boolean;
    error: string | null;
};

export function TwoFactorStep({ email, code, onCodeChange, onSubmit, onBack, submitting, error }: TwoFactorStepProps) {
  const text = useLabels("auth")
  const valid = /^\d{6}$/.test(code)
  return <form aria-describedby={error ? "login-error" : undefined}
    onSubmit={e => { e.preventDefault(); if (valid && !submitting) onSubmit() }}>
    <header><h1>{text("twoFactor.title")}</h1>
      <p>{text("twoFactor.subtitle")} {text("twoFactor.subtitleAs")} <bdi>{email}</bdi></p>
    </header>
    <Entry autoFocus id="twoFactorCode" label={text("twoFactor.code")} inputMode="numeric" autoComplete="one-time-code"
      maxLength={6} value={code} dir="ltr" required aria-invalid={!!error} placeholder={text("twoFactor.codePlaceholder")}
      onChange={e => onCodeChange(latinDigits(e.target.value).replace(/\D/g, "").slice(0, 6))} />
    {error && <div id="login-error" role="alert">{error}</div>}
    <Button type="submit" disabled={!valid || submitting}>
      {text(submitting ? "twoFactor.submitting" : "twoFactor.submit")}
    </Button>
    <Button variant="ghost" onClick={onBack} disabled={submitting}>{text("twoFactor.back")}</Button>
  </form>
}
