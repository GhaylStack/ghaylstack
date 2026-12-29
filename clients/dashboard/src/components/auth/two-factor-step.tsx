type TwoFactorStepProps = {
    email: string;
    code: string;
    onCodeChange: (code: string) => void;
    onSubmit: () => void;
    onBack: () => void;
    submitting: boolean;
    error: string | null;
};

import {useRef,useEffect} from "react";
import {useTranslation} from "react-i18next";
import {latinDigits} from "@/lib/regional";
import {Button} from "../ui/button";
export function TwoFactorStep({ email, code, onCodeChange, onSubmit, onBack, submitting, error, }: TwoFactorStepProps): import("react").JSX.Element {
  const {t} = useTranslation("auth");
  const input = useRef<HTMLInputElement>(null);
  useEffect(()=>{input.current?.focus();},[error]);
  return <form className="stack" aria-describedby={error ? "login-error" : undefined}
    onSubmit={event => {event.preventDefault(); if (code.length===6 && !submitting) onSubmit();}}>
    <h1>{t("twoFactor.title")}</h1>
    <p>{t("twoFactor.subtitle")} {t("twoFactor.subtitleAs")} <bdi>{email}</bdi></p>
    <label className="field">{t("twoFactor.code")}
      <input ref={input} dir="ltr" className="otp" autoComplete="one-time-code" inputMode="numeric" pattern="[0-9]{6}" maxLength={6}
        aria-invalid={!!error} placeholder={t("twoFactor.codePlaceholder")} value={code}
        onChange={event => onCodeChange(latinDigits(event.target.value).replace(/\D/g,"").slice(0,6))}/>
    </label>
    {error && <div id="login-error" className="notice error" role="alert">{error}</div>}
    <Button type="submit" disabled={submitting || code.length!==6}>{t(submitting ? "twoFactor.submitting" : "twoFactor.submit")}</Button>
    <Button variant="ghost" disabled={submitting} onClick={onBack}>{t("twoFactor.back")}</Button>
  </form>;
}
