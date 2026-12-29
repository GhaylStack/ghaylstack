import type { LucideIcon } from "lucide-react";
export type ToneIconTileTone = "primary" | "saffron" | "success" | "warning" | "destructive" | "info" | "muted";
export type ToneIconTileSize = "sm" | "md" | "lg";

import {cn} from "@/lib/cn";
export function ToneIconTile({ icon: Icon, tone, size, className, }: {
    icon: LucideIcon;
    tone?: ToneIconTileTone;
    size?: ToneIconTileSize;
    className?: string;
}): import("react").JSX.Element {
  return <span className={cn("tile","tile-"+(size ?? "md"),"tone-"+(tone ?? "primary"),className)}><Icon aria-hidden="true"/></span>;
}
