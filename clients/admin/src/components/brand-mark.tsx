import { BRAND_WORDMARK } from "@/lib/brand-wordmark"
import { cn } from "@/lib/cn"
import { useLabels } from "@/lib/text"

export function BrandMark({ className }: { className?: string }) {
  return <span className={cn("brand-mark", className)}>
    <img src="/logo-ghaylstack.svg" alt="GhaylStack" width={36} height={36}
      onError={e => {
        if (e.currentTarget.getAttribute("src") !== "/logo-ghaylstack.png") e.currentTarget.src = "/logo-ghaylstack.png"
      }} />
    <bdi dir="ltr" className="wordmark">{BRAND_WORDMARK.lead}<span>{BRAND_WORDMARK.accent}</span></bdi>
  </span>
}

export function BrandMarkXL({ className }: { className?: string }) {
  const text = useLabels("auth")
  return <div className={cn("brand-xl", className)}>
    <BrandMark />
    <span className="brand-caption ghayl-auth-brand-caption">{text("tagline.platformAdmin")}</span>
  </div>
}
