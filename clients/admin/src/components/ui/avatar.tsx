import { forwardRef, useState, type HTMLAttributes } from "react"
import { safeBrandAsset } from "@/lib/branding-assets"
import { cn } from "@/lib/cn"

type AvatarSize = "xs" | "sm" | "md" | "lg";
type Props = HTMLAttributes<HTMLSpanElement> & {
  name?: string | null, src?: string | null, size?: AvatarSize, status?: "online" | "offline" | "warning", halo?: boolean,
}

export const Avatar = forwardRef<HTMLSpanElement, Props>(
  function Avatar({ name, src, size = "md", className, status, halo, children, ...props }, ref) {
    const [failed, setFailed] = useState<string>()
    const url = safeBrandAsset(src)
    const initials = name?.trim().split(/\s+/).slice(0, 2).map(part => part[0]).join("").toUpperCase()
    return <span ref={ref} {...props} data-size={size} className={cn("avatar", halo && "halo", className)}>
      {url && failed !== url
        ? <img src={url} alt={name ?? ""} referrerPolicy="no-referrer" onError={() => setFailed(url)} />
        : children ?? (initials || "·")}
      {status && <span className="presence" data-state={status} />}
    </span>
  },
)
