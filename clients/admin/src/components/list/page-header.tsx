import type { ReactNode } from "react"
import { cn } from "@/lib/cn"
import { SectionRule, type SectionCrumb } from "@/components/section-rule"

type PageHeaderProps = {
    crumbs: SectionCrumb[];
    trailing?: ReactNode;
    title: string;
    badge?: ReactNode;
    description?: ReactNode;
    actions?: ReactNode;
    className?: string;
};

export function PageHeader({ crumbs, trailing, title, badge, description, actions, className }: PageHeaderProps) {
  return <header className={cn("stack", className)}>
    {(crumbs.length > 0 || trailing) && <SectionRule crumbs={crumbs} trailing={trailing} />}
    <div className="entity-header">
      <div className="grow">
        <div className="inline"><h1>{title}</h1>{badge}</div>
        {description && <div className="muted">{description}</div>}
      </div>
      <div className="inline actions">{actions}</div>
    </div>
  </header>
}
