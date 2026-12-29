import type { ReactNode } from "react"
import { cn } from "@/lib/cn"

type FormShellProps = {
    children: ReactNode;
    className?: string;
    maxWidth?: "md" | "lg" | "xl" | "full";
};
type FormSectionProps = {
    title: string;
    description?: ReactNode;
    tone?: "default" | "danger";
    children: ReactNode;
    className?: string;
};

export function FormShell({ children, className, maxWidth = "lg" }: FormShellProps) {
  return <div className={cn("form-shell stack", className)} data-width={maxWidth}>{children}</div>
}

export function FormSection({ title, description, tone, children, className }: FormSectionProps) {
  return <section className={cn("card stack", className)} data-tone={tone}>
    <header><h2>{title}</h2>{description && <div className="muted">{description}</div>}</header>
    {children}
  </section>
}

type Actions = { children: ReactNode, align?: "start" | "end" | "between", className?: string }
export function FormActions({ children, align = "end", className }: Actions) {
  return <div data-align={align} className={cn("inline form-actions", className)}>{children}</div>
}
