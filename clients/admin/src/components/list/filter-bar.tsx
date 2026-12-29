import type { ReactNode } from "react"
import { useLabels } from "@/lib/text"
import { cn } from "@/lib/cn"

type FilterBarProps = {
    children: ReactNode;
    trailing?: ReactNode;
    className?: string;
};

export function FilterBar({ children, trailing, className }: FilterBarProps) {
  const text = useLabels()
  return <div className={cn("filter-bar", className)} role="group" aria-label={text("filterBar.filters")}>
    {children}{trailing && <div className="trailing">{trailing}</div>}
  </div>
}
