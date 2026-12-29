import type { LucideIcon } from "lucide-react"
import { useLabels } from "@/lib/text"
import { ToneIconTile, type ToneIconTileTone } from "./tone-icon-tile"

export type EntityUnit = "account" | "event" | "grant" | "item" | "notification" | "role" | "subscription" | "tenant";
type Props = {
  icon: LucideIcon, title: React.ReactNode, tone?: ToneIconTileTone, total?: number | null,
  unit?: EntityUnit, description?: React.ReactNode, children?: React.ReactNode,
}

export function EntityPageHeader({ icon, title, tone, total, unit = "item", description, children }: Props) {
  const text = useLabels()
  return <header className="entity-header">
    <ToneIconTile icon={icon} tone={tone} size="lg" />
    <div className="grow">
      <div className="inline"><h1>{title}</h1>
        {total != null && <span className="pill">{text("unit." + unit, { count: total })}</span>}
      </div>
      {description && <p>{description}</p>}
    </div>
    {children && <div className="inline actions">{children}</div>}
  </header>
}
