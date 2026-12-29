import type { ReactNode } from "react"
import { cn } from "@/lib/cn"

export type SectionCrumb = {
    label: string;
    muted?: boolean;
};
export type SectionRuleProps = {
    crumbs: SectionCrumb[];
    trailing?: ReactNode;
    className?: string;
};

export function SectionRule({ crumbs, trailing, className }: SectionRuleProps) {
  return <div className={cn("section-rule", className)}>
    {crumbs.map(({ label, muted }, i) => <span key={i} className={muted ? "muted" : undefined}>{label}</span>)}
    <span className="line" />{trailing}
  </div>
}
