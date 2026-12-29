import type { ReactNode } from "react"
import { LockKeyhole } from "lucide-react"
import { useLocation } from "react-router-dom"
import { BrandMarkXL } from "@/components/brand-mark"
import { useLabels } from "@/lib/text"

type Props = {
  children: ReactNode, footer?: ReactNode, variant?: "login" | "recovery",
  tagline?: string, showSecurity?: boolean, showBuildLabel?: boolean,
}

export function AuthShell({ children, footer, variant = "recovery", tagline, showSecurity = true, showBuildLabel }: Props) {
  const text = useLabels("auth")
  const common = useLabels()
  return <main className="ghayl-auth-shell" data-variant={variant}>
    <div className="auth-column">
      <BrandMarkXL />
      {tagline && <p>{tagline}</p>}
      <section className="ghayl-auth-card">
        {children}
        {footer && <footer>{footer}</footer>}
      </section>
      <div className="auth-status">
        {showSecurity && <small className="secure"><LockKeyhole size={13} />{text("encrypted")}</small>}
        {showBuildLabel && <small className="ghayl-auth-build-label">{common("authShell.buildStatus")}</small>}
      </div>
    </div>
  </main>
}

export function useCultureLink() {
  const { search } = useLocation()
  const culture = new URLSearchParams(search).get("culture")
  return (base: string) => culture ? base + "?culture=" + encodeURIComponent(culture) : base
}
