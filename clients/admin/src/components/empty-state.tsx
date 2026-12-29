import { Inbox, type LucideIcon } from "lucide-react"
import { cn } from "@/lib/cn"

type EmptyStateProps = {
    icon?: LucideIcon;
    kicker?: string;
    title: string;
    description?: React.ReactNode;
    action?: React.ReactNode;
    className?: string;
};

export function EmptyState({ icon: Icon = Inbox, kicker, title, description, action, className }: EmptyStateProps) {
  return <div className={cn("empty", className)}>
    <Icon size={30} aria-hidden="true" />{kicker && <small>{kicker}</small>}
    <h2>{title}</h2>{description && <div className="muted">{description}</div>}{action}
  </div>
}
