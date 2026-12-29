import * as React from "react"
import { Slot } from "@radix-ui/react-slot"
import { cva, type VariantProps } from "class-variance-authority"
import { cn } from "@/lib/cn"

export const buttonVariants = cva("button", {
  variants: {
    variant: {
      default: "primary", signal: "primary", link: "link", destructive: "destructive",
      outline: "outline", secondary: "secondary", ghost: "ghost", soft: "soft", saffron: "saffron",
    },
    size: {
      default: "regular", lg: "large", sm: "small", xs: "compact", icon: "square",
      "icon-xs": "square compact", "icon-sm": "square small", "icon-lg": "square large",
    },
  },
  defaultVariants: { variant: "default", size: "default" },
})

export interface ButtonProps extends React.ButtonHTMLAttributes<HTMLButtonElement>, VariantProps<typeof buttonVariants> {
    asChild?: boolean;
}

export const Button = React.forwardRef<HTMLButtonElement, ButtonProps>(
  function Button({ asChild, className, size, variant, type, ...props }, ref) {
    const Control = asChild ? Slot : "button"
    return <Control ref={ref} type={asChild ? undefined : type ?? "button"}
      className={cn(buttonVariants({ variant, size }), className)} {...props} />
  },
)
