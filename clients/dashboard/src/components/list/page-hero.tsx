import type { ReactNode } from "react";

import {cn} from "@/lib/cn";
export function PageHero({ eyebrow, tenant, subEyebrow, title, badge, subtitle, actions, className, }: {
    eyebrow: string;
    tenant?: string;
    subEyebrow?: string;
    title: string;
    badge?: ReactNode;
    subtitle?: ReactNode;
    actions?: ReactNode;
    className?: string;
}): import("react").JSX.Element {
  return <header className={cn("page-heading",className)}>
    <div><small>{[eyebrow,tenant,subEyebrow].filter(Boolean).join(" · ")}</small>
      <h1>{title} {badge}</h1>{subtitle && <p>{subtitle}</p>}</div>
    {actions && <div className="actions">{actions}</div>}
  </header>;
}
