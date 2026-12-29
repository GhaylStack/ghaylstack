import type { ReactNode } from "react"
import { cn } from "@/lib/cn"

type FieldProps = {
    id: string;
    label: string;
    hint?: ReactNode;
    error?: string;
    required?: boolean;
    className?: string;
    children: ReactNode;
};

export function Field({ id, label, error, required, className, children, hint }: FieldProps) {
  return <div className={cn("field", className)}>
    <label htmlFor={id}>{label}{required && <span aria-hidden="true" className="danger"> *</span>}</label>
    {children}
    {hint && <small id={id + "-hint"}>{hint}</small>}
    {error && <small id={id + "-error"} role="alert" className="danger">{error}</small>}
  </div>
}
