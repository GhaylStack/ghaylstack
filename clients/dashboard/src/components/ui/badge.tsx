import {cva,type VariantProps} from "class-variance-authority";
import {cn} from "@/lib/cn";
export const badgeVariants = cva("badge",{variants:{
  variant:{"default":"tone-default","brand":"tone-brand","outline":"tone-outline","warning":"tone-warning","success":"tone-success","info":"tone-info","danger":"tone-danger"},
},defaultVariants:{variant:"default"}});
export interface BadgeProps extends React.HTMLAttributes<HTMLSpanElement>,VariantProps<typeof badgeVariants> {}
export function Badge({className,variant,...props}:BadgeProps){
  return <span className={cn(badgeVariants({variant}),className)} {...props}/>;
}
