import {forwardRef} from "react";
import {cn} from "@/lib/cn";
export const Skeleton = forwardRef<HTMLDivElement, React.HTMLAttributes<HTMLDivElement>>(function Skeleton({className,...props},ref){
  return <div ref={ref} {...props} className={cn("skeleton",className)} aria-hidden="true"/>;
});
