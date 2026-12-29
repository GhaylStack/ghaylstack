import { useState } from "react"
import { useGrants } from "@/auth/use-auth"
import { RouteGuard } from "@/auth/route-guard"
import { InboxPermissions } from "@/lib/permissions"
import { Bell, CheckCheck, RefreshCw } from "lucide-react"
import { Link } from "react-router-dom"
import { listNotifications } from "@/api/notifications"
import { useNotificationActions } from "@/components/notifications/use-actions"
import { EntityPageHeader, FilterBar } from "@/components/list"
import { EmptyState } from "@/components/empty-state"
import { Read } from "@/components/data"
import { Failure } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { useLabels } from "@/lib/text"

export function NotificationsInboxPage() {
  return <RouteGuard perms={[InboxPermissions.View]}><Inbox /></RouteGuard>
}

function Inbox() {
  const can = useGrants()
  const mark = can(InboxPermissions.MarkRead)
  const [unreadOnly, setUnread] = useState(true)
  const text = useLabels("notifications")
  const { read, all } = useNotificationActions()
  const inbox = useRead("notifications", { unreadOnly }, () => listNotifications({ unreadOnly, pageSize: 100 }))
  return <>
    <EntityPageHeader icon={Bell} title={text("inbox.title")} description={text("inbox.description")}
      total={inbox.data?.length} unit="notification">
      <Button variant="outline" disabled={inbox.isFetching} onClick={() => void inbox.refetch()}>
        <RefreshCw size={15} />{text("inbox.refresh")}
      </Button>
      {mark && <Button onClick={() => all.mutate()} disabled={all.isPending || !inbox.data?.some(item => !item.readAtUtc)}>
        <CheckCheck size={17} />{text(all.isPending ? "inbox.marking" : "inbox.markAllRead")}
      </Button>}
    </EntityPageHeader>
    <FilterBar>{[true, false].map(flag => <Button key={String(flag)} size="sm"
      variant={unreadOnly === flag ? "default" : "outline"} aria-pressed={unreadOnly === flag} onClick={() => setUnread(flag)}>
      {text(flag ? "filter.unread" : "filter.all")}
    </Button>)}</FilterBar>
    {(read.error || all.error) && <Failure error={read.error || all.error} />}
    <Read query={inbox} loading={text("inbox.loading")} failure={text("inbox.loadError")}>
      {items => !items.length ? <EmptyState kicker={text("inbox.empty.kicker")}
        title={text(unreadOnly ? "inbox.empty.unreadTitle" : "inbox.empty.allTitle")}
        description={text(unreadOnly ? "inbox.empty.unreadDesc" : "inbox.empty.allDesc")} /> :
        <div className="rows">{items.map(item => <article className="row" key={item.id} data-unread={!item.readAtUtc}>
          <div className="grow">
            <h2>{item.title}</h2><p>{item.body}</p><small>{item.source} · {formatDateTime(item.createdAtUtc)}</small>
          </div>
          {item.link && /^\/(?![/\\])[^\\]*$/.test(item.link) && <Link to={item.link}>{text("row.open")}</Link>}
          {mark && !item.readAtUtc && <Button size="sm" variant="outline" disabled={read.isPending} onClick={() => read.mutate(item.id)}>
            {text("row.markRead")}
          </Button>}
        </article>)}</div>}
    </Read>
  </>
}
