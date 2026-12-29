import type { LucideIcon } from "lucide-react"
import { cn } from "@/lib/cn"

type Props = {
  title?: string, icon?: LucideIcon, description?: React.ReactNode, footer?: React.ReactNode,
  className?: string, children: React.ReactNode,
}
export function SettingsSection({ title, icon: Icon, description, footer, className, children }: Props) {
  return <section className={cn("card stack", className)}>
    {(title || description) && <header>
      <h2 className="inline">{Icon && <Icon size={18} />}{title}</h2>
      {description && <div className="muted">{description}</div>}
    </header>}
    {children}
    {footer && <footer>{footer}</footer>}
  </section>
}
