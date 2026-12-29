import { forwardRef } from "react"
import { Root, type LabelProps } from "@radix-ui/react-label"
import { cn } from "@/lib/cn"

export const Label = forwardRef<HTMLLabelElement, LabelProps>(function Label({ className, ...props }, ref) {
  return <Root {...props} ref={ref} className={cn("label", className)} />
})
