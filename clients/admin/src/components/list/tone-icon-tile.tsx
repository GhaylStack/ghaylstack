import type { LucideIcon } from "lucide-react"
import { cn } from "@/lib/cn"

export type ToneIconTileTone = "primary" | "saffron" | "success" | "warning" | "destructive" | "info" | "muted";
export type ToneIconTileSize = "sm" | "md" | "lg";
type Props = { icon: LucideIcon, tone?: ToneIconTileTone, size?: ToneIconTileSize, className?: string }

export function ToneIconTile({ icon: Icon, tone = "primary", size = "md", className }: Props) {
  return <span className={cn("tone-tile", tone, className)} data-size={size} aria-hidden="true">
    <Icon size={{ sm: 16, md: 21, lg: 25 }[size]} />
  </span>
}
