import {forwardRef} from "react";
import {cn} from "@/lib/cn";
type Props = React.HTMLAttributes<HTMLDivElement>;
function part(style:string) {
  return forwardRef<HTMLDivElement,Props>(function CardPart({className,...props},ref) {
    return <div ref={ref} className={cn(style,className)} {...props}/>;
  });
}
export const Card = forwardRef<HTMLDivElement,Props & {interactive?:boolean}>(function Card({interactive,className,...props},ref){
  return <div {...props} ref={ref} className={cn("panel",interactive && "interactive",className)}/>;
});
export const CardHeader = part("section-heading");
export const CardTitle = part("title");
export const CardDescription = part("muted");
export const CardContent = part("stack");
export const CardFooter = part("actions");
