import * as Menu from "@radix-ui/react-dropdown-menu";
import {forwardRef} from "react";
import {useTranslation} from "react-i18next";
import { Link } from "react-router-dom";
import {cn} from "@/lib/cn";
export function DropdownMenu(props:Menu.DropdownMenuProps) {
  const {i18n} = useTranslation();
  return <Menu.Root dir={i18n.dir()} {...props}/>;
}
export const DropdownMenuTrigger = Menu.Trigger;
export const DropdownMenuPortal = Menu.Portal;
export const DropdownMenuGroup = Menu.Group;
export const DropdownMenuLabel = Menu.Label;
export const DropdownMenuSeparator = Menu.Separator;
export const DropdownMenuContent = forwardRef<HTMLDivElement,Menu.DropdownMenuContentProps>(function DropdownMenuContent({className,...props},ref) {
  return <Menu.Portal><Menu.Content data-slot="dropdown-menu-content" ref={ref}
    align="end" sideOffset={8} collisionPadding={10} className={cn("menu",className)} {...props}/></Menu.Portal>;
});
export const DropdownMenuItem = forwardRef<HTMLDivElement,Menu.DropdownMenuItemProps & {destructive?:boolean}>(
  function DropdownMenuItem({destructive,className,...props},ref) {
    return <Menu.Item className={cn("menu-item",destructive && "danger",className)} ref={ref} {...props}/>;
  });
export const DropdownMenuLinkItem = forwardRef<HTMLDivElement,Menu.DropdownMenuItemProps & {href:string}>(
  function DropdownMenuLinkItem({href,children,...props},ref){
    return <DropdownMenuItem asChild ref={ref} {...props}><Link to={href}>{children}</Link></DropdownMenuItem>;
  });
export function DropdownMenuRow({className,...props}:React.HTMLAttributes<HTMLDivElement>) {
  return <div className={cn("row",className)} {...props}/>;
}
