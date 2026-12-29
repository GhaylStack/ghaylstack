import { forwardRef, type HTMLAttributes } from "react"
import * as Menu from "@radix-ui/react-dropdown-menu"
import { Link } from "react-router-dom"
import { useTranslation } from "react-i18next"
import { cn } from "@/lib/cn"

export function DropdownMenu(props: Menu.DropdownMenuProps) {
  const { i18n } = useTranslation()
  return <Menu.Root dir={i18n.dir()} {...props} />
}
export const DropdownMenuTrigger = Menu.Trigger
export const DropdownMenuPortal = Menu.Portal
export const DropdownMenuGroup = Menu.Group
export const DropdownMenuContent = forwardRef<HTMLDivElement, Menu.DropdownMenuContentProps>(
  function DropdownMenuContent({ className, sideOffset = 6, ...props }, ref) {
    return <Menu.Portal>
      <Menu.Content {...props} sideOffset={sideOffset} ref={ref}
        data-slot="dropdown-menu-content" className={cn("menu", className)} />
    </Menu.Portal>
  },
)

type ItemProps = Menu.DropdownMenuItemProps
export const DropdownMenuItem = forwardRef<HTMLDivElement, ItemProps & { destructive?: boolean }>(
  function DropdownMenuItem({ destructive, className, ...props }, ref) {
    return <Menu.Item {...props} className={cn("menu-item", destructive && "danger", className)} ref={ref} />
  },
)
export const DropdownMenuLinkItem = forwardRef<HTMLDivElement, ItemProps & { href: string }>(
  function DropdownMenuLinkItem({ href, children, ...props }, ref) {
    return <DropdownMenuItem asChild {...props} ref={ref}><Link to={href}>{children}</Link></DropdownMenuItem>
  },
)
export const DropdownMenuLabel = Menu.Label
export const DropdownMenuSeparator = Menu.Separator

export function DropdownMenuRow({ className, ...props }: HTMLAttributes<HTMLDivElement>) {
  return <div className={cn("menu-row", className)} {...props} />
}
