import type { ReactNode } from "react";

import {LockKeyhole} from "lucide-react";
import {useTranslation} from "react-i18next";
import {BRAND_WORDMARK} from "@/lib/brand-wordmark";
export function AuthHeadline({ lead, accent, trail, }: {
    lead?: string;
    accent?: string;
    trail?: string;
}): import("react").JSX.Element {
  return <h1>{lead} {accent && <span className="accent">{accent}</span>}{trail}</h1>;
}

export function AuthShell({ children, footer, variant, }: {
    children: ReactNode;
    footer?: ReactNode;
    variant?: "login" | "recovery";
}): import("react").JSX.Element {
  const {t} = useTranslation("auth");
  return <main className="ghayl-auth-shell" data-variant={variant ?? "recovery"}>
    <div className="ghayl-auth-card">
      <header className="identity-lockup">
        <img width={46} height={46} src="/logo-ghaylstack.svg" alt="GhaylStack"/>
        <div><strong dir="ltr">{BRAND_WORDMARK.lead}<span>{BRAND_WORDMARK.accent}</span></strong>
        <div className="ghayl-auth-brand-caption">
          {t("shell.tagline").split(/(\.NET 11)/).map((part,index)=>index%2?<bdi dir="ltr" key={index}>{part}</bdi>:part)}
        </div></div>
      </header>
      {children}{footer}
      <footer className="ghayl-auth-build-label"><span>{t("shell.footer")}</span><LockKeyhole/><span>{t("shell.encrypted")}</span></footer>
    </div>
  </main>;
}
