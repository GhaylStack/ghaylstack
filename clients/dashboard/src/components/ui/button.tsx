import {forwardRef,type ButtonHTMLAttributes} from "react";
import {Slot} from "@radix-ui/react-slot";
import {cva,type VariantProps} from "class-variance-authority";
import {cn} from "@/lib/cn";
export const buttonVariants = cva("button",{
  variants:{
    variant:{"default":"btn-default","link":"btn-link","destructive":"btn-destructive","outline":"btn-outline","secondary":"btn-secondary","ghost":"btn-ghost","soft":"btn-soft","saffron":"btn-saffron"},
    size:{"default":"size-default","xs":"size-xs","sm":"size-sm","lg":"size-lg","icon":"size-icon","icon-xs":"size-icon-xs","icon-sm":"size-icon-sm","icon-lg":"size-icon-lg"},
  },defaultVariants:{variant:"default",size:"default"},
});
export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement>,VariantProps<typeof buttonVariants>{asChild?:boolean}
export const Button = forwardRef<HTMLButtonElement,ButtonProps>(function Button({asChild,type,variant,size,className,...props},ref) {
  const Root = asChild ? Slot : "button";
  return <Root ref={ref} type={asChild ? undefined : type ?? "button"} className={cn(buttonVariants({variant,size}),className)} {...props}/>;
});
