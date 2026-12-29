import { useEffect, useRef } from "react"
import { useGrants } from "@/auth/use-auth"
import { InboxPermissions } from "@/lib/permissions"
import { useQueryClient } from "@tanstack/react-query"
import { Bell, CheckCheck } from "lucide-react"
import { toast } from "sonner"
import { Link } from "react-router-dom"
import { getUnreadCount, listNotifications } from "@/api/notifications"
import { useRead } from "@/hooks/operations"
import { useRealtimeEvent } from "@/realtime/realtime-context"
import { useLabels } from "@/lib/text"
import { Button } from "@/components/ui/button"
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLinkItem,
  DropdownMenuTrigger } from "@/components/ui/dropdown-menu"
import { useNotificationActions } from "./use-actions"

export function NotificationBell() {
  const can = useGrants()
  return can(InboxPermissions.View) ? <Preview mark={can(InboxPermissions.MarkRead)} /> : null
}

function Preview({ mark }: { mark: boolean }) {
  const text = useLabels("notifications")
  const query = useQueryClient()
  const timer = useRef<number | undefined>(undefined)
  const { read, all } = useNotificationActions()
  const count = useRead("notifications", "count", getUnreadCount, { refetchInterval: 60000 })
  const recent = useRead("notifications", "preview", () => listNotifications({ pageSize: 8 }))
  useRealtimeEvent("NotificationCreated", () => {
    if (timer.current !== undefined) return
    timer.current = window.setTimeout(() => {
      timer.current = undefined
      void query.invalidateQueries({ queryKey: ["notifications"] })
    }, 200)
  })
  useEffect(() => () => window.clearTimeout(timer.current), [])
  const unread = count.data ?? 0
  return <DropdownMenu>
    <DropdownMenuTrigger asChild>
      <Button variant="ghost" size="icon" className="bell" aria-label={unread
        ? text("bell.ariaUnread", { count: unread }) : text("bell.ariaDefault")}>
        <Bell size={18} />{unread > 0 && <span>{unread > 99 ? "99+" : unread}</span>}
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent className="bell-menu" align="end">
      <div className="menu-label">{text("bell.heading")}</div>
      {recent.isPending && <div role="status">{text("bell.loading")}</div>}
      {recent.isError && <div role="alert">{text("inbox.loadError")}</div>}
      {recent.data?.length === 0 && <p>{text("bell.empty")}</p>}
      {recent.data?.map(item => <DropdownMenuItem key={item.id} asChild
        onSelect={() => {
          if (mark && !item.readAtUtc) read.mutate(item.id, { onError: () => toast.error(text("toast.markReadFailed")) })
        }}>
        <Link to="/notifications" className="notification-title" data-unread={!item.readAtUtc}>
          <strong>{item.title}</strong>{item.body && <small>{item.body}</small>}
        </Link>
      </DropdownMenuItem>)}
      {mark && unread > 0 && <DropdownMenuItem disabled={all.isPending} onSelect={() => all.mutate(undefined, {
        onError: () => toast.error(text("toast.markAllFailed")),
      })}>
        <CheckCheck size={15} />{text("bell.markAllRead")}
      </DropdownMenuItem>}
      <DropdownMenuLinkItem href="/notifications">{text("bell.viewAll")}</DropdownMenuLinkItem>
    </DropdownMenuContent>
  </DropdownMenu>
}
