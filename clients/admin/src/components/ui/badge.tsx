import { cva, type VariantProps } from "class-variance-authority"
import { cn } from "@/lib/cn"

export const badgeVariants = cva("badge", {
  variants: { variant: {
    default: "neutral", outline: "bordered", warning: "warning", success: "success",
    info: "info", danger: "danger", muted: "muted", brand: "brand",
  } },
  defaultVariants: { variant: "default" },
})

export interface BadgeProps extends React.HTMLAttributes<HTMLSpanElement>, VariantProps<typeof badgeVariants> {
}

export function Badge({ variant, className, ...props }: BadgeProps) {
  return <span {...props} className={cn(badgeVariants({ variant }), className)} />
}
