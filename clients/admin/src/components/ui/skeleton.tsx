import { forwardRef, type HTMLAttributes } from "react"
import { cn } from "@/lib/cn"

export const Skeleton = forwardRef<HTMLDivElement, HTMLAttributes<HTMLDivElement>>(
  function Skeleton({ className, ...props }, ref) {
    return <div aria-hidden="true" {...props} className={cn("skeleton", className)} ref={ref} />
  },
)
