import type { ReactNode } from "react"
import { cn } from "@/lib/cn"

export type StatTone = "default" | "signal" | "success" | "warning" | "danger" | "info";
type StatProps = {
    label: string;
    value: ReactNode;
    hint?: ReactNode;
    tone?: StatTone;
    className?: string;
};
type StatStripProps = {
    cols?: 2 | 3 | 4;
    children: ReactNode;
    className?: string;
};

export function Stat({ label, value, hint, tone, className }: StatProps) {
  return <div className={cn("stat", className)}>
    <div className="meta">{label}</div><strong className={tone}>{value}</strong>{hint && <small>{hint}</small>}
  </div>
}

export function StatStrip({ cols = 4, children, className }: StatStripProps) {
  return <div className={cn("stat-strip", className)} data-cols={cols}>{children}</div>
}
